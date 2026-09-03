using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Procurement;

/// <summary>
/// Writes stock off the books at weighted average cost against a damage reason. Unlike a
/// supplier return there is no counterparty, so the value lands in an expense account and
/// flows straight into the profit and loss.
/// </summary>
public class DamageNote : SoftDeletableEntity
{
    public string DamageNoteNo { get; set; } = null!;
    public DateOnly DamageDate { get; set; }
    public long DamageReasonId { get; set; }

    /// <summary>Optional traceability when the damage is attributable to a specific receipt.</summary>
    public long? GrnId { get; set; }
    public long? SupplierId { get; set; }

    public string? ReportedBy { get; set; }
    public string? Remarks { get; set; }

    public decimal TotalValue { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateTime? SubmittedOn { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTime? CancelledOn { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }

    public DamageReason DamageReason { get; set; } = null!;
    public Grn? Grn { get; set; }
    public Supplier? Supplier { get; set; }
    public ICollection<DamageNoteLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.DamageNote;
}

public class DamageNoteLine : BaseEntity
{
    public long DamageNoteId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }

    public decimal Quantity { get; set; }
    /// <summary>Weighted average cost captured at approval time, not at entry time.</summary>
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
    public string? BatchNo { get; set; }
    public string? Remarks { get; set; }

    public DamageNote DamageNote { get; set; } = null!;
    public Item Item { get; set; } = null!;
}
