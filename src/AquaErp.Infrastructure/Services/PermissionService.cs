using AquaErp.Application.Abstractions;
using AquaErp.Application.Dtos.Security;
using AquaErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AquaErp.Infrastructure.Services;

/// <summary>
/// Resolves effective access.
///
/// The rules, in order: a form switched off system wide is denied to everyone, administrators
/// then get everything, and otherwise the group privilege is the baseline which a per-user row
/// replaces outright for that form. Results are cached per user because the menu and every
/// guarded endpoint ask the same question repeatedly within a request.
/// </summary>
public sealed class PermissionService(AquaErpDbContext db, IMemoryCache cache) : IPermissionService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    private static string UserKey(long userId) => $"perm:user:{userId}";

    public async Task<bool> HasPermissionAsync(
        long userId, string formCode, FormAction action, CancellationToken ct = default)
    {
        var permissions = await GetEffectivePermissionsAsync(userId, ct);
        var permission = permissions.FirstOrDefault(
            p => string.Equals(p.FormCode, formCode, StringComparison.OrdinalIgnoreCase));

        if (permission is null) return false;

        return action switch
        {
            FormAction.View => permission.CanView,
            FormAction.Insert => permission.CanInsert,
            FormAction.Modify => permission.CanModify,
            FormAction.Delete => permission.CanDelete,
            FormAction.Print => permission.CanPrint,
            FormAction.Approve => permission.CanApprove,
            _ => false
        };
    }

    public async Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(
        long userId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(UserKey(userId), out IReadOnlyList<UserPermissionDto>? cached) && cached is not null)
        {
            return cached;
        }

        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.UserGroupId, u.UserGroup.IsAdministrator, u.IsActive })
            .FirstOrDefaultAsync(ct);

        if (user is null || !user.IsActive)
        {
            return [];
        }

        // Only forms that are switched on can ever be granted, administrator included. That is
        // what makes the enable/disable toggle a genuine kill switch.
        var forms = await db.SystemForms
            .AsNoTracking()
            .Where(f => f.IsActive && f.IsEnabled)
            .Select(f => new { f.Id, f.Code, f.Route })
            .ToListAsync(ct);

        List<UserPermissionDto> result;

        if (user.IsAdministrator)
        {
            result = forms
                .Select(f => new UserPermissionDto(f.Code, f.Route, true, true, true, true, true, true))
                .ToList();
        }
        else
        {
            var groupPrivileges = await db.GroupFormPrivileges
                .AsNoTracking()
                .Where(p => p.UserGroupId == user.UserGroupId)
                .ToDictionaryAsync(p => p.FormId, ct);

            var userOverrides = await db.UserFormPrivileges
                .AsNoTracking()
                .Where(p => p.UserId == userId)
                .ToDictionaryAsync(p => p.FormId, ct);

            result = [];
            foreach (var form in forms)
            {
                // A user row is a replacement, not an addition, so an admin can revoke a single
                // page from one person without editing the whole group.
                var effective = userOverrides.TryGetValue(form.Id, out var over)
                    ? new { over.CanView, over.CanInsert, over.CanModify, over.CanDelete, over.CanPrint, over.CanApprove }
                    : groupPrivileges.TryGetValue(form.Id, out var grp)
                        ? new { grp.CanView, grp.CanInsert, grp.CanModify, grp.CanDelete, grp.CanPrint, grp.CanApprove }
                        : null;

                if (effective is null || !effective.CanView) continue;

                result.Add(new UserPermissionDto(
                    form.Code, form.Route,
                    effective.CanView, effective.CanInsert, effective.CanModify,
                    effective.CanDelete, effective.CanPrint, effective.CanApprove));
            }
        }

        cache.Set(UserKey(userId), (IReadOnlyList<UserPermissionDto>)result, CacheDuration);
        return result;
    }

    public async Task<IReadOnlyList<MenuModuleDto>> GetMenuAsync(long userId, CancellationToken ct = default)
    {
        var permissions = await GetEffectivePermissionsAsync(userId, ct);
        var viewable = permissions.Where(p => p.CanView).Select(p => p.FormCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (viewable.Count == 0) return [];

        var modules = await db.SystemModules
            .AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.SortOrder)
            .Select(m => new
            {
                m.Id,
                m.Code,
                m.Name,
                m.Icon,
                m.SortOrder,
                Forms = m.Forms
                    .Where(f => f.IsActive && f.IsEnabled)
                    .OrderBy(f => f.SortOrder)
                    .Select(f => new MenuFormDto(f.Id, f.Code, f.Name, f.Route, f.Icon, f.SortOrder))
                    .ToList()
            })
            .ToListAsync(ct);

        // Drop forms the user cannot view, then drop any module left with nothing in it.
        return modules
            .Select(m => new MenuModuleDto(
                m.Id, m.Code, m.Name, m.Icon, m.SortOrder,
                m.Forms.Where(f => viewable.Contains(f.Code)).ToList()))
            .Where(m => m.Forms.Count > 0)
            .ToList();
    }

    public void InvalidateUser(long userId) => cache.Remove(UserKey(userId));

    /// <summary>
    /// A group change affects everyone in it, so every member cache entry has to go. The member
    /// list is small and this happens only when an admin edits access, so a query is fine here.
    /// </summary>
    public void InvalidateGroup(long userGroupId)
    {
        var memberIds = db.Users
            .AsNoTracking()
            .Where(u => u.UserGroupId == userGroupId)
            .Select(u => u.Id)
            .ToList();

        foreach (var id in memberIds)
        {
            cache.Remove(UserKey(id));
        }
    }
}
