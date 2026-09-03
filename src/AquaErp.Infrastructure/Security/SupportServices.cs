using System.Security.Claims;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Entities.Security;
using AquaErp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;

namespace AquaErp.Infrastructure.Security;

/// <summary>Claim names shared by the token issuer and the request-scoped reader.</summary>
public static class AquaClaims
{
    public const string UserId = "uid";
    public const string UserCode = "ucode";
    public const string UserGroupId = "gid";
    public const string IsAdministrator = "admin";
}

/// <summary>Reads the caller identity out of the bearer token for the current request.</summary>
public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public long? UserId =>
        long.TryParse(Principal?.FindFirstValue(AquaClaims.UserId), out var id) ? id : null;

    public string? Username => Principal?.FindFirstValue(ClaimTypes.Name);

    public string? FullName => Principal?.FindFirstValue(ClaimTypes.GivenName);

    public long? UserGroupId =>
        long.TryParse(Principal?.FindFirstValue(AquaClaims.UserGroupId), out var id) ? id : null;

    public bool IsAdministrator =>
        bool.TryParse(Principal?.FindFirstValue(AquaClaims.IsAdministrator), out var admin) && admin;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

/// <summary>
/// Clock fixed to the factory time zone rather than the server locale, so a shift that starts
/// at six in the morning is recorded as six regardless of where the server is hosted.
/// </summary>
public sealed class DateTimeProvider : IDateTimeProvider
{
    private static readonly TimeZoneInfo FactoryZone = ResolveZone();

    public DateTime UtcNow => DateTime.UtcNow;

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, FactoryZone);

    public DateOnly Today => DateOnly.FromDateTime(Now);

    private static TimeZoneInfo ResolveZone()
    {
        // Windows and Linux name the same zone differently; try both before falling back.
        foreach (var id in new[] { "Sri Lanka Standard Time", "Asia/Colombo" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.Utc;
    }
}

public sealed class BcryptPasswordHasher : IPasswordHasher
{
    // Eleven rounds is a deliberate balance: strong enough for an on-premise ERP, fast enough
    // that a shift change with many simultaneous sign-ins does not queue.
    private const int WorkFactor = 11;

    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);

    public bool Verify(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            // A malformed stored hash is a failed sign-in, never an unhandled error.
            return false;
        }
    }
}

/// <summary>
/// Writes the audit trail on its own context instance so a logging failure, or a rollback of
/// the business transaction, cannot take the log with it or the other way round.
/// </summary>
public sealed class ActivityLogger(
    AquaErpDbContext db,
    ICurrentUser currentUser,
    IDateTimeProvider clock) : IActivityLogger
{
    public async Task LogAsync(
        string action, string? entityName = null, long? entityId = null,
        string? documentNo = null, string? details = null, CancellationToken ct = default)
    {
        try
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = currentUser.UserId,
                Username = currentUser.Username,
                Action = action,
                EntityName = entityName,
                EntityId = entityId,
                DocumentNo = documentNo,
                Details = details?.Length > 2000 ? details[..2000] : details,
                IpAddress = currentUser.IpAddress,
                CreatedOn = clock.UtcNow
            });

            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Auditing must never be the reason a business action fails.
        }
    }
}
