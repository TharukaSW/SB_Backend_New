using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

/// <summary>The five actions a form can expose, plus approval rights.</summary>
public abstract class FormPrivilegeBase : AuditableEntity
{
    public long FormId { get; set; }
    public bool CanView { get; set; }
    public bool CanInsert { get; set; }
    public bool CanModify { get; set; }
    public bool CanDelete { get; set; }
    public bool CanPrint { get; set; }
    public bool CanApprove { get; set; }

    public SystemForm Form { get; set; } = null!;
}

/// <summary>Baseline privileges every member of the group receives.</summary>
public class GroupFormPrivilege : FormPrivilegeBase
{
    public long UserGroupId { get; set; }
    public UserGroup UserGroup { get; set; } = null!;
}

/// <summary>
/// Per-user override. When a row exists it fully replaces the group row for that form,
/// which lets an admin grant or revoke a single page for a single person.
/// </summary>
public class UserFormPrivilege : FormPrivilegeBase
{
    public long UserId { get; set; }
    public User User { get; set; } = null!;
}
