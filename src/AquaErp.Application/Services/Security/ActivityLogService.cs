using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Security;

public record ActivityLogDto(
    long Id,
    long? UserId,
    string? Username,
    string Action,
    string? EntityName,
    long? EntityId,
    string? DocumentNo,
    string? Details,
    string? IpAddress,
    DateTime CreatedOn);

public interface IActivityLogService
{
    Task<PagedResult<ActivityLogDto>> GetPagedAsync(QueryParameters query, CancellationToken ct = default);
}

/// <summary>
/// Reads the audit trail. Append only by design, so there is no write side here: the trail is
/// worth nothing if it can be edited after the fact.
/// </summary>
public sealed class ActivityLogService(IApplicationDbContext db) : IActivityLogService
{
    public async Task<PagedResult<ActivityLogDto>> GetPagedAsync(
        QueryParameters query, CancellationToken ct = default)
    {
        var source = db.ActivityLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(l =>
                l.Action.Contains(term) ||
                (l.Username != null && l.Username.Contains(term)) ||
                (l.DocumentNo != null && l.DocumentNo.Contains(term)) ||
                (l.EntityName != null && l.EntityName.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(l => l.CreatedOn).ThenByDescending(l => l.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(l => new ActivityLogDto(
                l.Id, l.UserId, l.Username, l.Action, l.EntityName, l.EntityId,
                l.DocumentNo, l.Details, l.IpAddress, l.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<ActivityLogDto>.Create(rows, query.Page, query.PageSize, total);
    }
}
