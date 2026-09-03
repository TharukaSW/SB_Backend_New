using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Accounting;

/// <summary>
/// A single node of the chart of accounts. Parents are presentation groups and carry no
/// postings; only leaf accounts with IsPostable accept journal lines.
/// </summary>
public class ChartOfAccount : AuditableEntity
{
    public string AccountCode { get; set; } = null!;
    public string AccountName { get; set; } = null!;
    public AccountType AccountType { get; set; }
    public NormalBalance NormalBalance { get; set; }

    public long? ParentId { get; set; }
    /// <summary>Depth in the tree, 1 for top level. Maintained on save to keep reports cheap.</summary>
    public int Level { get; set; } = 1;
    /// <summary>Only leaves are postable. Group accounts roll up their children.</summary>
    public bool IsPostable { get; set; } = true;
    /// <summary>Control accounts are posted to by the system only, never by manual journals.</summary>
    public bool IsControlAccount { get; set; }
    public bool IsActive { get; set; } = true;

    public ChartOfAccount? Parent { get; set; }
    public ICollection<ChartOfAccount> Children { get; set; } = [];
}
