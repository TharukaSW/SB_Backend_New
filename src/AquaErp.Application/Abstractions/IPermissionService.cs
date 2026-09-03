using AquaErp.Application.Dtos.Security;

namespace AquaErp.Application.Abstractions;

/// <summary>The five actions plus approval that a form can grant.</summary>
public enum FormAction
{
    View = 1,
    Insert = 2,
    Modify = 3,
    Delete = 4,
    Print = 5,
    Approve = 6
}

/// <summary>
/// Resolves what a user may do. Group privileges are the baseline and a per-user row, when
/// present, replaces the group row for that form outright. Administrators short circuit to
/// full access, and a form switched off system wide is denied to everyone including them.
/// </summary>
public interface IPermissionService
{
    Task<bool> HasPermissionAsync(long userId, string formCode, FormAction action, CancellationToken ct = default);

    /// <summary>Every form the user can see, already merged, for the sidebar and route guards.</summary>
    Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(long userId, CancellationToken ct = default);

    /// <summary>Sidebar tree of modules and the forms within them that the user may view.</summary>
    Task<IReadOnlyList<MenuModuleDto>> GetMenuAsync(long userId, CancellationToken ct = default);

    /// <summary>Drops any cached permission set for a user after their access changes.</summary>
    void InvalidateUser(long userId);
    void InvalidateGroup(long userGroupId);
}
