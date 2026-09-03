using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// Defines the approval chain for one transaction type. Several rows per transaction type
/// give it several approval levels, walked in SeqNo order. An optional value threshold lets
/// a level engage only for documents above a certain amount.
/// </summary>
public class TransactionApprovalSetup : AuditableEntity
{
    public TransactionTypeCode TransactionType { get; set; }
    public long ApprovalLevelId { get; set; }
    /// <summary>Position in the chain, starting at 1. Lower numbers approve first.</summary>
    public int SeqNo { get; set; }
    /// <summary>When false the level can be skipped by any later approver.</summary>
    public bool IsMandatory { get; set; } = true;
    /// <summary>Level engages only when the document net total is at or above this value.</summary>
    public decimal MinimumAmount { get; set; }
    public bool IsActive { get; set; } = true;

    public ApprovalLevel ApprovalLevel { get; set; } = null!;
}
