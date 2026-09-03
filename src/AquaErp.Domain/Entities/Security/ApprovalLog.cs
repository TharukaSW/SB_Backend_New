using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// One row per required approval step of one document, created when the document is
/// submitted. The rows are the audit trail and the pending-approval work list at once.
/// </summary>
public class ApprovalLog : BaseEntity
{
    public TransactionTypeCode TransactionType { get; set; }
    /// <summary>Primary key of the source document. Not a foreign key because it spans several tables.</summary>
    public long DocumentId { get; set; }
    public string DocumentNo { get; set; } = null!;
    public long ApprovalLevelId { get; set; }
    public int SeqNo { get; set; }

    public ApprovalAction Action { get; set; } = ApprovalAction.Pending;
    public long? ActionedByUserId { get; set; }
    public DateTime? ActionedOn { get; set; }
    public string? Remarks { get; set; }

    public decimal DocumentAmount { get; set; }
    public DateTime CreatedOn { get; set; }

    public ApprovalLevel ApprovalLevel { get; set; } = null!;
    public User? ActionedByUser { get; set; }
}
