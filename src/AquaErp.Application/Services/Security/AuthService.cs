using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Security;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Security;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Security;

/// <summary>Issued by the infrastructure layer; kept as an interface so the service stays testable.</summary>
public interface IAccessTokenIssuer
{
    (string Token, DateTime ExpiresOn) CreateAccessToken(User user);
    string CreateRefreshToken();
    int RefreshTokenDays { get; }
}

public interface IAuthService
{
    Task<Result<AuthResultDto>> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<Result<AuthResultDto>> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task<Result> LogoutAsync(string refreshToken, CancellationToken ct = default);
    Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
    Task<CurrentUserDto?> GetCurrentUserAsync(CancellationToken ct = default);
}

/// <summary>
/// Sign in, refresh and password change.
///
/// A failed sign in never says which half was wrong, and repeated failures lock the account
/// for a short window so a weak password cannot be brute forced from the shop floor terminal.
/// Refresh tokens rotate on every use, so a stolen one stops working as soon as the real user
/// refreshes.
/// </summary>
public sealed class AuthService(
    IApplicationDbContext db,
    IPasswordHasher passwordHasher,
    IAccessTokenIssuer tokens,
    IPermissionService permissions,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IAuthService
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(15);

    public async Task<Result<AuthResultDto>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Result<AuthResultDto>.Fail("INVALID_CREDENTIALS", "Enter both a username and a password.");
        }

        var username = request.Username.Trim();

        var user = await db.Users
            .Include(u => u.UserGroup)
            .FirstOrDefaultAsync(u => u.Username == username, ct);

        if (user is null)
        {
            // Same message and roughly the same work as a wrong password, so the response does
            // not reveal whether the username exists.
            passwordHasher.Verify(request.Password, "$2a$11$0000000000000000000000000000000000000000000000000000");
            return Result<AuthResultDto>.Fail("INVALID_CREDENTIALS", "The username or password is incorrect.");
        }

        if (user.LockedUntil is { } lockedUntil && lockedUntil > clock.UtcNow)
        {
            var minutes = Math.Ceiling((lockedUntil - clock.UtcNow).TotalMinutes);
            return Result<AuthResultDto>.Fail("ACCOUNT_LOCKED",
                $"This account is locked for another {minutes:N0} minutes after too many failed attempts.");
        }

        if (!passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            user.FailedLoginCount++;

            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockedUntil = clock.UtcNow.Add(LockoutWindow);
                user.FailedLoginCount = 0;
            }

            await db.SaveChangesAsync(ct);
            return Result<AuthResultDto>.Fail("INVALID_CREDENTIALS", "The username or password is incorrect.");
        }

        if (!user.IsActive)
        {
            return Result<AuthResultDto>.Fail("ACCOUNT_INACTIVE",
                "This account is inactive. Contact your administrator.");
        }

        if (!user.UserGroup.IsActive)
        {
            return Result<AuthResultDto>.Fail("GROUP_INACTIVE",
                "The access level assigned to this account is inactive. Contact your administrator.");
        }

        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.LastLoginOn = clock.UtcNow;

        var auth = await IssueAsync(user, ct);

        await activity.LogAsync("LOGIN", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result<AuthResultDto>.Success(auth);
    }

    public async Task<Result<AuthResultDto>> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var existing = await db.RefreshTokens
            .Include(t => t.User).ThenInclude(u => u.UserGroup)
            .FirstOrDefaultAsync(t => t.Token == request.RefreshToken, ct);

        if (existing is null || existing.RevokedOn is not null || existing.ExpiresOn <= clock.UtcNow)
        {
            return Result<AuthResultDto>.Fail("INVALID_REFRESH_TOKEN",
                "This session has expired. Please sign in again.");
        }

        if (!existing.User.IsActive)
        {
            return Result<AuthResultDto>.Fail("ACCOUNT_INACTIVE",
                "This account is inactive. Contact your administrator.");
        }

        var auth = await IssueAsync(existing.User, ct);

        // Rotate: the old token is retired and points at its replacement, so reuse is detectable.
        existing.RevokedOn = clock.UtcNow;
        existing.ReplacedByToken = auth.RefreshToken;

        await db.SaveChangesAsync(ct);
        return Result<AuthResultDto>.Success(auth);
    }

    public async Task<Result> LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.Token == refreshToken, ct);

        if (token is { RevokedOn: null })
        {
            token.RevokedOn = clock.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        await activity.LogAsync("LOGOUT", nameof(User), currentUser.UserId, ct: ct);
        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail("UNAUTHENTICATED", "You must be signed in to change your password.");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        if (!passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
        {
            return Result.Fail("INVALID_CREDENTIALS", "The current password is incorrect.");
        }

        var validation = ValidatePasswordStrength(request.NewPassword);
        if (validation.IsFailure) return validation;

        if (passwordHasher.Verify(request.NewPassword, user.PasswordHash))
        {
            return Result.Fail("PASSWORD_REUSED", "The new password must be different from the current one.");
        }

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;

        // Every other session for this user is ended, since the password they used is now stale.
        var sessions = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedOn == null)
            .ToListAsync(ct);

        foreach (var session in sessions)
        {
            session.RevokedOn = clock.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PASSWORD_CHANGED", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result.Success();
    }

    public async Task<CurrentUserDto?> GetCurrentUserAsync(CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId) return null;

        var user = await db.Users
            .AsNoTracking()
            .Include(u => u.UserGroup)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        return user is null ? null : await BuildCurrentUserAsync(user, ct);
    }

    private async Task<AuthResultDto> IssueAsync(User user, CancellationToken ct)
    {
        var (accessToken, expiresOn) = tokens.CreateAccessToken(user);
        var refreshToken = tokens.CreateRefreshToken();

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            Token = refreshToken,
            ExpiresOn = clock.UtcNow.AddDays(tokens.RefreshTokenDays),
            CreatedOn = clock.UtcNow,
            CreatedByIp = currentUser.IpAddress
        });

        await db.SaveChangesAsync(ct);

        return new AuthResultDto(accessToken, refreshToken, expiresOn, await BuildCurrentUserAsync(user, ct));
    }

    /// <summary>
    /// The shell needs identity, menu and privileges together, so all three are returned on
    /// sign in and on refresh. Privileges are read live rather than carried in the token, which
    /// is what lets an admin revoke a page and have it take effect on the next request.
    /// </summary>
    private async Task<CurrentUserDto> BuildCurrentUserAsync(User user, CancellationToken ct)
    {
        var effectivePermissions = await permissions.GetEffectivePermissionsAsync(user.Id, ct);
        var menu = await permissions.GetMenuAsync(user.Id, ct);

        var groupName = user.UserGroup?.Name
                        ?? await db.UserGroups.Where(g => g.Id == user.UserGroupId)
                            .Select(g => g.Name).FirstOrDefaultAsync(ct)
                        ?? string.Empty;

        var isAdministrator = user.UserGroup?.IsAdministrator
                              ?? await db.UserGroups.Where(g => g.Id == user.UserGroupId)
                                  .Select(g => g.IsAdministrator).FirstOrDefaultAsync(ct);

        return new CurrentUserDto(
            user.Id, user.UserCode, user.Username, user.FullName, user.Email,
            user.UserGroupId, groupName, isAdministrator, user.MustChangePassword,
            user.EmployeeId, effectivePermissions, menu);
    }

    /// <summary>
    /// Deliberately modest rules: long enough to resist guessing, simple enough that shop floor
    /// staff are not driven to writing passwords on the terminal.
    /// </summary>
    private static Result ValidatePasswordStrength(string password)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            errors.Add("The password must be at least 8 characters long.");
        if (!password.Any(char.IsLetter))
            errors.Add("The password must contain at least one letter.");
        if (!password.Any(char.IsDigit))
            errors.Add("The password must contain at least one number.");

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("WEAK_PASSWORD", "The password does not meet the minimum requirements.", errors);
    }
}
