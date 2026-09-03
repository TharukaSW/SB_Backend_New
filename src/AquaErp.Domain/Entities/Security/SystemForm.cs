using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// One row per page in the application. The frontend sidebar and route guards are both
/// driven from this table, so enabling or disabling a page is pure configuration - no
/// code change and no redeploy.
/// </summary>
public class SystemForm : BaseEntity
{
    public long ModuleId { get; set; }
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    /// <summary>Angular route this form maps to, e.g. "/procurement/purchase-orders".</summary>
    public string Route { get; set; } = null!;
    public string? Icon { get; set; }
    public int SortOrder { get; set; }

    /// <summary>True when the form owns a document that can be routed through approval levels.</summary>
    public bool IsTransaction { get; set; }
    /// <summary>Set for transactional forms; links the page to its approval and GL configuration.</summary>
    public TransactionTypeCode? TransactionType { get; set; }

    /// <summary>Switches the page off system-wide regardless of anyone's privileges.</summary>
    public bool IsEnabled { get; set; } = true;
    public bool IsActive { get; set; } = true;

    public SystemModule Module { get; set; } = null!;
    public ICollection<GroupFormPrivilege> GroupPrivileges { get; set; } = [];
    public ICollection<UserFormPrivilege> UserPrivileges { get; set; } = [];
}
