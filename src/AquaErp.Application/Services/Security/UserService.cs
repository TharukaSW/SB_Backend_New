using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Security;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Security;

public interface IUserService
{
    Task<PagedResult<UserListDto>> GetPagedAsync(QueryParameters query, CancellationToken ct = default);
    Task<UserDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(CreateUserRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, UpdateUserRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> ResetPasswordAsync(long id, ResetPasswordRequest request, CancellationToken ct = default);
    Task<Result> SetActiveAsync(long id, bool isActive, CancellationToken ct = default);
    Task<Result> UnlockAsync(long id, CancellationToken ct = default);
    Task<Result> SaveApprovalLevelsAsync(long id, SaveUserApprovalLevelsRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default);
}

/// <summary>
/// User accounts. Deleting is soft and guarded, because a user id appears on years of audit
/// trail and approval history that must stay attributable.
/// </summary>
public sealed class UserService(
    IApplicationDbContext db,
    IPasswordHasher passwordHasher,
    IPermissionService permissions,
    IActivityLogger activity,
    ICurrentUser currentUser,
    IDateTimeProvider clock) : IUserService
{
    public async Task<PagedResult<UserListDto>> GetPagedAsync(
        QueryParameters query, CancellationToken ct = default)
    {
        var source = db.Users.AsNoTracking();

        if (query.IsActive is { } active) source = source.Where(u => u.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(u =>
                u.UserCode.Contains(term) ||
                u.Username.Contains(term) ||
                u.FullName.Contains(term) ||
                (u.Email != null && u.Email.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(u => u.FullName)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(u => new UserListDto(
                u.Id, u.UserCode, u.Username, u.FullName, u.Email, u.Phone,
                u.UserGroupId, u.UserGroup.Name,
                u.Employee != null ? u.Employee.FullName : null,
                u.IsActive, u.LastLoginOn))
            .ToListAsync(ct);

        return PagedResult<UserListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<UserDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Users
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new UserDetailDto(
                u.Id, u.UserCode, u.Username, u.FullName, u.Email, u.Phone,
                u.UserGroupId, u.UserGroup.Name,
                u.EmployeeId, u.Employee != null ? u.Employee.FullName : null,
                u.IsActive, u.MustChangePassword, u.LastLoginOn,
                u.Privileges.Select(p => new UserFormPrivilegeDto(
                    p.FormId, p.Form.Code, p.Form.Name,
                    p.CanView, p.CanInsert, p.CanModify, p.CanDelete, p.CanPrint, p.CanApprove)).ToList(),
                u.ApprovalLevels.Select(a => new UserApprovalLevelDto(
                    a.Id, (int)a.TransactionType, a.TransactionType.ToString(),
                    a.ApprovalLevelId, a.ApprovalLevel.Name, a.IsActive)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(
            request.UserCode, request.Username, request.UserGroupId, request.EmployeeId, null, ct);

        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return Result<long>.Fail("WEAK_PASSWORD", "The password must be at least 8 characters long.");
        }

        var user = new User
        {
            UserCode = request.UserCode.Trim(),
            Username = request.Username.Trim().ToLowerInvariant(),
            FullName = request.FullName.Trim(),
            Email = request.Email,
            Phone = request.Phone,
            PasswordHash = passwordHasher.Hash(request.Password),
            UserGroupId = request.UserGroupId,
            EmployeeId = request.EmployeeId,
            IsActive = request.IsActive,
            MustChangePassword = request.MustChangePassword
        };

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("USER_CREATED", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result<long>.Success(user.Id);
    }

    public async Task<Result> UpdateAsync(long id, UpdateUserRequest request, CancellationToken ct = default)
    {
        var user = await db.Users.Include(u => u.UserGroup).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        var validation = await ValidateAsync(
            user.UserCode, user.Username, request.UserGroupId, request.EmployeeId, id, ct);
        if (validation.IsFailure) return validation;

        // Moving the last administrator out would leave nobody able to administer the system.
        if (user.UserGroup.IsAdministrator && request.UserGroupId != user.UserGroupId)
        {
            var otherAdmins = await db.Users.CountAsync(
                u => u.UserGroupId == user.UserGroupId && u.Id != id && u.IsActive, ct);

            if (otherAdmins == 0)
            {
                return Result.Fail("LAST_ADMINISTRATOR",
                    "This is the only active administrator. Promote another user before changing this one.");
            }
        }

        user.FullName = request.FullName.Trim();
        user.Email = request.Email;
        user.Phone = request.Phone;
        user.UserGroupId = request.UserGroupId;
        user.EmployeeId = request.EmployeeId;
        user.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        permissions.InvalidateUser(id);

        await activity.LogAsync("USER_UPDATED", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var user = await db.Users.Include(u => u.UserGroup).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        if (currentUser.UserId == id)
        {
            return Result.Fail("SELF_DELETE", "You cannot delete your own account.");
        }

        if (user.UserGroup.IsAdministrator)
        {
            var otherAdmins = await db.Users.CountAsync(
                u => u.UserGroupId == user.UserGroupId && u.Id != id && u.IsActive, ct);

            if (otherAdmins == 0)
            {
                return Result.Fail("LAST_ADMINISTRATOR", "The only administrator account cannot be deleted.");
            }
        }

        // Soft delete keeps the audit trail and approval history attributable.
        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
        permissions.InvalidateUser(id);

        await activity.LogAsync("USER_DELETED", nameof(User), id, user.UserCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(
        long id, ResetPasswordRequest request, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
        {
            return Result.Fail("WEAK_PASSWORD", "The password must be at least 8 characters long.");
        }

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = request.MustChangePassword;
        user.FailedLoginCount = 0;
        user.LockedUntil = null;

        // A reset ends every existing session for that user.
        var sessions = await db.RefreshTokens
            .Where(t => t.UserId == id && t.RevokedOn == null)
            .ToListAsync(ct);

        foreach (var session in sessions) session.RevokedOn = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("USER_PASSWORD_RESET", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SetActiveAsync(long id, bool isActive, CancellationToken ct = default)
    {
        var user = await db.Users.Include(u => u.UserGroup).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        if (!isActive && currentUser.UserId == id)
        {
            return Result.Fail("SELF_DEACTIVATE", "You cannot deactivate your own account.");
        }

        if (!isActive && user.UserGroup.IsAdministrator)
        {
            var otherAdmins = await db.Users.CountAsync(
                u => u.UserGroupId == user.UserGroupId && u.Id != id && u.IsActive, ct);

            if (otherAdmins == 0)
            {
                return Result.Fail("LAST_ADMINISTRATOR", "The only active administrator cannot be deactivated.");
            }
        }

        user.IsActive = isActive;
        await db.SaveChangesAsync(ct);
        permissions.InvalidateUser(id);

        await activity.LogAsync(isActive ? "USER_ACTIVATED" : "USER_DEACTIVATED",
            nameof(User), user.Id, user.UserCode, ct: ct);

        return Result.Success();
    }

    public async Task<Result> UnlockAsync(long id, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        user.LockedUntil = null;
        user.FailedLoginCount = 0;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("USER_UNLOCKED", nameof(User), user.Id, user.UserCode, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Grants a user the authority to approve particular levels of particular transaction types.
    /// A user may hold several, and several users may hold the same one.
    /// </summary>
    public async Task<Result> SaveApprovalLevelsAsync(
        long id, SaveUserApprovalLevelsRequest request, CancellationToken ct = default)
    {
        var user = await db.Users
            .Include(u => u.ApprovalLevels)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        var errors = new List<string>();

        var levelIds = request.Levels.Select(l => l.ApprovalLevelId).Distinct().ToList();
        var validLevels = await db.ApprovalLevels
            .Where(l => levelIds.Contains(l.Id))
            .Select(l => l.Id).ToListAsync(ct);

        foreach (var missing in levelIds.Except(validLevels))
        {
            errors.Add($"Approval level {missing} does not exist.");
        }

        foreach (var entry in request.Levels.Where(e => !Enum.IsDefined((TransactionTypeCode)e.TransactionType)))
        {
            errors.Add($"Transaction type {entry.TransactionType} is not recognised.");
        }

        var duplicates = request.Levels
            .GroupBy(l => new { l.TransactionType, l.ApprovalLevelId })
            .Where(g => g.Count() > 1)
            .ToList();

        if (duplicates.Count > 0)
        {
            errors.Add("The same transaction type and approval level has been assigned more than once.");
        }

        if (errors.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The approval levels could not be saved.", errors);
        }

        db.UserApprovalLevels.RemoveRange(user.ApprovalLevels);
        user.ApprovalLevels.Clear();

        foreach (var entry in request.Levels)
        {
            user.ApprovalLevels.Add(new UserApprovalLevel
            {
                TransactionType = (TransactionTypeCode)entry.TransactionType,
                ApprovalLevelId = entry.ApprovalLevelId,
                IsActive = entry.IsActive
            });
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("USER_APPROVAL_LEVELS_SAVED", nameof(User), user.Id, user.UserCode,
            $"{request.Levels.Count} assignments", ct);

        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default)
    {
        var source = db.Users.AsNoTracking().Where(u => u.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            source = source.Where(u => u.Username.Contains(term) || u.FullName.Contains(term));
        }

        return await source
            .OrderBy(u => u.FullName).Take(50)
            .Select(u => new LookupDto(u.Id, u.UserCode, u.FullName))
            .ToListAsync(ct);
    }

    private async Task<Result> ValidateAsync(
        string userCode, string username, long userGroupId, long? employeeId, long? existingId,
        CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(userCode)) errors.Add("A user code is required.");
        if (string.IsNullOrWhiteSpace(username)) errors.Add("A username is required.");

        var normalised = username.Trim().ToLowerInvariant();

        if (await db.Users.IgnoreQueryFilters()
                .AnyAsync(u => u.Username == normalised && u.Id != existingId && !u.IsDeleted, ct))
        {
            errors.Add($"Username {normalised} is already taken.");
        }

        if (await db.Users.IgnoreQueryFilters()
                .AnyAsync(u => u.UserCode == userCode && u.Id != existingId && !u.IsDeleted, ct))
        {
            errors.Add($"User code {userCode} is already in use.");
        }

        if (!await db.UserGroups.AnyAsync(g => g.Id == userGroupId && g.IsActive, ct))
        {
            errors.Add("The selected access level does not exist or is inactive.");
        }

        if (employeeId is { } id)
        {
            if (!await db.Employees.AnyAsync(e => e.Id == id, ct))
            {
                errors.Add("The selected employee does not exist.");
            }
            else if (await db.Users.AnyAsync(u => u.EmployeeId == id && u.Id != existingId, ct))
            {
                errors.Add("That employee is already linked to another user account.");
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The user could not be saved.", errors);
    }
}
