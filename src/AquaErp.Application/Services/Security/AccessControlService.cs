using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Security;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Security;

public interface IAccessControlService
{
    Task<IReadOnlyList<UserGroupListDto>> GetGroupsAsync(CancellationToken ct = default);
    Task<UserGroupDetailDto?> GetGroupAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateGroupAsync(SaveUserGroupRequest request, CancellationToken ct = default);
    Task<Result> UpdateGroupAsync(long id, SaveUserGroupRequest request, CancellationToken ct = default);
    Task<Result> DeleteGroupAsync(long id, CancellationToken ct = default);
    Task<Result> SaveGroupPrivilegesAsync(long id, SaveGroupPrivilegesRequest request, CancellationToken ct = default);
    /// <summary>Copies one group's whole privilege matrix onto another, for setting up a similar level quickly.</summary>
    Task<Result> CopyGroupPrivilegesAsync(long fromGroupId, long toGroupId, CancellationToken ct = default);

    Task<IReadOnlyList<SystemFormDto>> GetFormsAsync(CancellationToken ct = default);
    Task<Result> ToggleFormAsync(long formId, ToggleFormRequest request, CancellationToken ct = default);

    Task<UserGroupDetailDto?> GetUserPrivilegesAsync(long userId, CancellationToken ct = default);
    Task<Result> SaveUserPrivilegesAsync(long userId, SaveUserPrivilegesRequest request, CancellationToken ct = default);
    Task<Result> ClearUserOverridesAsync(long userId, CancellationToken ct = default);
}

/// <summary>
/// Everything an administrator uses to decide who can open which page and do what on it.
///
/// The screens are driven from the SystemForms table, so a new page appears in the matrix as
/// soon as it is seeded, without a code change here. Three switches stack: a form can be turned
/// off system wide, a group grants the baseline, and a per user row overrides that group for
/// one page.
/// </summary>
public sealed class AccessControlService(
    IApplicationDbContext db,
    IPermissionService permissions,
    IActivityLogger activity) : IAccessControlService
{
    public async Task<IReadOnlyList<UserGroupListDto>> GetGroupsAsync(CancellationToken ct = default)
        => await db.UserGroups
            .AsNoTracking()
            .OrderByDescending(g => g.IsAdministrator).ThenBy(g => g.Name)
            .Select(g => new UserGroupListDto(
                g.Id, g.Code, g.Name, g.Description, g.IsAdministrator, g.IsSystemGroup, g.IsActive,
                db.Users.Count(u => u.UserGroupId == g.Id)))
            .ToListAsync(ct);

    /// <summary>
    /// Returns the complete matrix, not only what is granted, so the administrator sees every
    /// page in the system and can tick boxes directly rather than hunting for missing rows.
    /// </summary>
    public async Task<UserGroupDetailDto?> GetGroupAsync(long id, CancellationToken ct = default)
    {
        var group = await db.UserGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);
        if (group is null) return null;

        var granted = await db.GroupFormPrivileges
            .AsNoTracking()
            .Where(p => p.UserGroupId == id)
            .ToDictionaryAsync(p => p.FormId, ct);

        var modules = await LoadFormMatrixAsync(
            formId => granted.TryGetValue(formId, out var p)
                ? new PrivilegeFlags(p.CanView, p.CanInsert, p.CanModify, p.CanDelete, p.CanPrint, p.CanApprove)
                // An administrator group has no rows to read, so show the matrix fully ticked.
                : group.IsAdministrator
                    ? PrivilegeFlags.All
                    : PrivilegeFlags.None,
            ct);

        return new UserGroupDetailDto(
            group.Id, group.Code, group.Name, group.Description,
            group.IsAdministrator, group.IsSystemGroup, group.IsActive, modules);
    }

    public async Task<Result<long>> CreateGroupAsync(SaveUserGroupRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateGroupAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var group = new UserGroup
        {
            Code = request.Code.Trim(),
            Name = request.Name.Trim(),
            Description = request.Description,
            IsActive = request.IsActive
        };

        db.UserGroups.Add(group);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("USER_GROUP_CREATED", nameof(UserGroup), group.Id, group.Code, ct: ct);
        return Result<long>.Success(group.Id);
    }

    public async Task<Result> UpdateGroupAsync(long id, SaveUserGroupRequest request, CancellationToken ct = default)
    {
        var group = await db.UserGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (group is null) return Result.Fail("NOT_FOUND", "Access level not found.");

        var validation = await ValidateGroupAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        // Deactivating the administrator group would lock everyone out of the access screens.
        if (group.IsAdministrator && !request.IsActive)
        {
            return Result.Fail("ADMIN_GROUP_PROTECTED", "The administrator access level cannot be deactivated.");
        }

        group.Code = request.Code.Trim();
        group.Name = request.Name.Trim();
        group.Description = request.Description;
        group.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        permissions.InvalidateGroup(id);

        await activity.LogAsync("USER_GROUP_UPDATED", nameof(UserGroup), group.Id, group.Code, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteGroupAsync(long id, CancellationToken ct = default)
    {
        var group = await db.UserGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (group is null) return Result.Fail("NOT_FOUND", "Access level not found.");

        if (group.IsSystemGroup || group.IsAdministrator)
        {
            return Result.Fail("SYSTEM_GROUP_PROTECTED", "A built in access level cannot be deleted.");
        }

        var memberCount = await db.Users.CountAsync(u => u.UserGroupId == id, ct);
        if (memberCount > 0)
        {
            return Result.Fail("IN_USE",
                $"{memberCount} users are assigned to this access level. Move them first.");
        }

        db.UserGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        permissions.InvalidateGroup(id);

        await activity.LogAsync("USER_GROUP_DELETED", nameof(UserGroup), id, group.Code, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Replaces the group matrix wholesale. Anything not sent is revoked, which is what makes
    /// the screen behave the way an administrator expects when they untick a box.
    /// </summary>
    public async Task<Result> SaveGroupPrivilegesAsync(
        long id, SaveGroupPrivilegesRequest request, CancellationToken ct = default)
    {
        var group = await db.UserGroups
            .Include(g => g.Privileges)
            .FirstOrDefaultAsync(g => g.Id == id, ct);

        if (group is null) return Result.Fail("NOT_FOUND", "Access level not found.");

        if (group.IsAdministrator)
        {
            return Result.Fail("ADMIN_GROUP_PROTECTED",
                "The administrator access level always has full access and cannot be restricted.");
        }

        var validFormIds = await db.SystemForms.Select(f => f.Id).ToListAsync(ct);
        var unknown = request.Privileges.Select(p => p.FormId).Except(validFormIds).ToList();
        if (unknown.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "One or more pages do not exist.",
                unknown.Select(f => $"Page {f} does not exist.").ToList());
        }

        db.GroupFormPrivileges.RemoveRange(group.Privileges);
        group.Privileges.Clear();

        // Only rows that grant something are stored; an all-false row is the same as no row.
        foreach (var entry in request.Privileges.Where(HasAnyGrant))
        {
            group.Privileges.Add(new GroupFormPrivilege
            {
                FormId = entry.FormId,
                // Any action implies being able to open the page.
                CanView = true,
                CanInsert = entry.CanInsert,
                CanModify = entry.CanModify,
                CanDelete = entry.CanDelete,
                CanPrint = entry.CanPrint,
                CanApprove = entry.CanApprove
            });
        }

        await db.SaveChangesAsync(ct);
        permissions.InvalidateGroup(id);

        await activity.LogAsync("GROUP_PRIVILEGES_SAVED", nameof(UserGroup), id, group.Code,
            $"{group.Privileges.Count} pages granted", ct);

        return Result.Success();
    }

    public async Task<Result> CopyGroupPrivilegesAsync(
        long fromGroupId, long toGroupId, CancellationToken ct = default)
    {
        if (fromGroupId == toGroupId)
        {
            return Result.Fail("INVALID_REQUEST", "Choose two different access levels.");
        }

        var target = await db.UserGroups
            .Include(g => g.Privileges)
            .FirstOrDefaultAsync(g => g.Id == toGroupId, ct);

        if (target is null) return Result.Fail("NOT_FOUND", "The target access level was not found.");

        if (target.IsAdministrator)
        {
            return Result.Fail("ADMIN_GROUP_PROTECTED",
                "The administrator access level always has full access and cannot be overwritten.");
        }

        var source = await db.GroupFormPrivileges
            .AsNoTracking()
            .Where(p => p.UserGroupId == fromGroupId)
            .ToListAsync(ct);

        db.GroupFormPrivileges.RemoveRange(target.Privileges);
        target.Privileges.Clear();

        foreach (var privilege in source)
        {
            target.Privileges.Add(new GroupFormPrivilege
            {
                FormId = privilege.FormId,
                CanView = privilege.CanView,
                CanInsert = privilege.CanInsert,
                CanModify = privilege.CanModify,
                CanDelete = privilege.CanDelete,
                CanPrint = privilege.CanPrint,
                CanApprove = privilege.CanApprove
            });
        }

        await db.SaveChangesAsync(ct);
        permissions.InvalidateGroup(toGroupId);

        await activity.LogAsync("GROUP_PRIVILEGES_COPIED", nameof(UserGroup), toGroupId, target.Code,
            $"Copied {source.Count} pages from group {fromGroupId}", ct);

        return Result.Success();
    }

    public async Task<IReadOnlyList<SystemFormDto>> GetFormsAsync(CancellationToken ct = default)
        => await db.SystemForms
            .AsNoTracking()
            .OrderBy(f => f.Module.SortOrder).ThenBy(f => f.SortOrder)
            .Select(f => new SystemFormDto(
                f.Id, f.ModuleId, f.Module.Name, f.Code, f.Name, f.Route, f.Icon, f.SortOrder,
                f.IsTransaction, f.TransactionType == null ? null : (int)f.TransactionType, f.IsEnabled))
            .ToListAsync(ct);

    /// <summary>
    /// The system wide kill switch for a page. It outranks every privilege, including an
    /// administrator's, so a page under maintenance is genuinely closed to everyone.
    /// </summary>
    public async Task<Result> ToggleFormAsync(
        long formId, ToggleFormRequest request, CancellationToken ct = default)
    {
        var form = await db.SystemForms.FirstOrDefaultAsync(f => f.Id == formId, ct);
        if (form is null) return Result.Fail("NOT_FOUND", "Page not found.");

        // Disabling the access screens themselves would leave nobody able to re-enable them.
        if (!request.IsEnabled && form.Code is "USER_GROUP" or "FORM_ACCESS" or "USER")
        {
            return Result.Fail("CORE_PAGE_PROTECTED",
                "The user, access level and page access screens cannot be disabled, or nobody could restore access.");
        }

        form.IsEnabled = request.IsEnabled;
        await db.SaveChangesAsync(ct);

        // Every cached permission set mentions this form, so all of them are now stale.
        foreach (var userId in await db.Users.Select(u => u.Id).ToListAsync(ct))
        {
            permissions.InvalidateUser(userId);
        }

        await activity.LogAsync("FORM_TOGGLED", nameof(SystemForm), form.Id, form.Code,
            request.IsEnabled ? "Enabled" : "Disabled", ct);

        return Result.Success();
    }

    /// <summary>
    /// The per user matrix. Where an override exists it is shown; otherwise the group baseline
    /// is shown, so the administrator can see what the user has today before changing it.
    /// </summary>
    public async Task<UserGroupDetailDto?> GetUserPrivilegesAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users
            .AsNoTracking()
            .Include(u => u.UserGroup)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null) return null;

        var overrides = await db.UserFormPrivileges
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => p.FormId, ct);

        var groupPrivileges = await db.GroupFormPrivileges
            .AsNoTracking()
            .Where(p => p.UserGroupId == user.UserGroupId)
            .ToDictionaryAsync(p => p.FormId, ct);

        var modules = await LoadFormMatrixAsync(
            formId =>
            {
                if (user.UserGroup.IsAdministrator) return PrivilegeFlags.All;

                if (overrides.TryGetValue(formId, out var over))
                    return new PrivilegeFlags(over.CanView, over.CanInsert, over.CanModify,
                        over.CanDelete, over.CanPrint, over.CanApprove);

                if (groupPrivileges.TryGetValue(formId, out var grp))
                    return new PrivilegeFlags(grp.CanView, grp.CanInsert, grp.CanModify,
                        grp.CanDelete, grp.CanPrint, grp.CanApprove);

                return PrivilegeFlags.None;
            },
            ct);

        return new UserGroupDetailDto(
            user.Id, user.UserCode, user.FullName,
            $"Overrides on top of the {user.UserGroup.Name} access level",
            user.UserGroup.IsAdministrator, false, user.IsActive, modules);
    }

    public async Task<Result> SaveUserPrivilegesAsync(
        long userId, SaveUserPrivilegesRequest request, CancellationToken ct = default)
    {
        var user = await db.Users
            .Include(u => u.Privileges)
            .Include(u => u.UserGroup)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null) return Result.Fail("NOT_FOUND", "User not found.");

        if (user.UserGroup.IsAdministrator)
        {
            return Result.Fail("ADMIN_USER_PROTECTED",
                "An administrator always has full access, so per page overrides do not apply.");
        }

        var validFormIds = await db.SystemForms.Select(f => f.Id).ToListAsync(ct);
        var unknown = request.Privileges.Select(p => p.FormId).Except(validFormIds).ToList();
        if (unknown.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "One or more pages do not exist.",
                unknown.Select(f => $"Page {f} does not exist.").ToList());
        }

        db.UserFormPrivileges.RemoveRange(user.Privileges);
        user.Privileges.Clear();

        foreach (var entry in request.Privileges)
        {
            user.Privileges.Add(new UserFormPrivilege
            {
                FormId = entry.FormId,
                CanView = entry.CanView,
                CanInsert = entry.CanInsert,
                CanModify = entry.CanModify,
                CanDelete = entry.CanDelete,
                CanPrint = entry.CanPrint,
                CanApprove = entry.CanApprove
            });
        }

        await db.SaveChangesAsync(ct);
        permissions.InvalidateUser(userId);

        await activity.LogAsync("USER_PRIVILEGES_SAVED", nameof(User), userId, user.UserCode,
            $"{user.Privileges.Count} overrides stored", ct);

        return Result.Success();
    }

    /// <summary>Drops every override so the user falls back to their group baseline.</summary>
    public async Task<Result> ClearUserOverridesAsync(long userId, CancellationToken ct = default)
    {
        var overrides = await db.UserFormPrivileges.Where(p => p.UserId == userId).ToListAsync(ct);

        if (overrides.Count == 0) return Result.Success();

        db.UserFormPrivileges.RemoveRange(overrides);
        await db.SaveChangesAsync(ct);
        permissions.InvalidateUser(userId);

        await activity.LogAsync("USER_OVERRIDES_CLEARED", nameof(User), userId, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Loads every module and form once and applies the caller's resolver to each, so the group
    /// screen and the user screen share one shape and one query.
    /// </summary>
    private async Task<List<GroupModulePrivilegeDto>> LoadFormMatrixAsync(
        Func<long, PrivilegeFlags> resolve, CancellationToken ct)
    {
        var modules = await db.SystemModules
            .AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.SortOrder)
            .Select(m => new
            {
                m.Id,
                m.Name,
                m.Icon,
                Forms = m.Forms
                    .Where(f => f.IsActive)
                    .OrderBy(f => f.SortOrder)
                    .Select(f => new { f.Id, f.Code, f.Name, f.Route, f.IsTransaction, f.IsEnabled })
                    .ToList()
            })
            .ToListAsync(ct);

        return modules
            .Where(m => m.Forms.Count > 0)
            .Select(m => new GroupModulePrivilegeDto(
                m.Id, m.Name, m.Icon,
                m.Forms.Select(f =>
                {
                    var flags = resolve(f.Id);
                    return new GroupFormPrivilegeDto(
                        f.Id, f.Code, f.Name, f.Route, f.IsTransaction, f.IsEnabled,
                        flags.View, flags.Insert, flags.Modify, flags.Delete, flags.Print, flags.Approve);
                }).ToList()))
            .ToList();
    }

    private async Task<Result> ValidateGroupAsync(
        SaveUserGroupRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Code)) errors.Add("A code is required.");
        if (string.IsNullOrWhiteSpace(request.Name)) errors.Add("A name is required.");

        if (await db.UserGroups.AnyAsync(g => g.Code == request.Code && g.Id != existingId, ct))
            errors.Add($"Code {request.Code} is already in use.");

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The access level could not be saved.", errors);
    }

    private static bool HasAnyGrant(PrivilegeEntry entry)
        => entry.CanView || entry.CanInsert || entry.CanModify
           || entry.CanDelete || entry.CanPrint || entry.CanApprove;

    private readonly record struct PrivilegeFlags(
        bool View, bool Insert, bool Modify, bool Delete, bool Print, bool Approve)
    {
        public static PrivilegeFlags All => new(true, true, true, true, true, true);
        public static PrivilegeFlags None => new(false, false, false, false, false, false);
    }
}
