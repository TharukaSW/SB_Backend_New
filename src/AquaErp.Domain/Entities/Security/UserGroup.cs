using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// An access level. Users inherit every privilege of their group; per-user overrides
/// are layered on top. Admin groups bypass privilege checks entirely.
/// </summary>
public class UserGroup : AuditableEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    /// <summary>Grants unconditional access to every form and action. Reserved for the administrator group.</summary>
    public bool IsAdministrator { get; set; }
    /// <summary>System groups cannot be deleted, only edited.</summary>
    public bool IsSystemGroup { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<User> Users { get; set; } = [];
    public ICollection<GroupFormPrivilege> Privileges { get; set; } = [];
}
