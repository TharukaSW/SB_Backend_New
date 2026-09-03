using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Procurement;

/// <summary>
/// Goods sent back to a supplier. Always traced to the GRN line that brought them in, so
/// the return is costed at the exact receipt cost rather than the current average, and the
/// receivable from the supplier reconciles to the original invoice.
/// </summary>
public class SupplierReturn : SoftDeletableEntity
{
    public string ReturnNo { get; set; } = null!;
    public DateOnly ReturnDate { get; set; }
    public long SupplierId { get; set; }
    public long? GrnId { get; set; }

    public string? Reason { get; set; }
    public string? DebitNoteNo { get; set; }
    public string? Remarks { get; set; }

    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetTotal { get; set; }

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

    public Supplier Supplier { get; set; } = null!;
    public Grn? Grn { get; set; }
    public ICollection<SupplierReturnLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.SupplierReturn;
}

public class SupplierReturnLine : BaseEntity
{
    public long SupplierReturnId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }
    /// <summary>The receipt line being reversed. Supplies the original cost.</summary>
    public long? GrnLineId { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public string? Remarks { get; set; }

    public SupplierReturn SupplierReturn { get; set; } = null!;
    public Item Item { get; set; } = null!;
    public GrnLine? GrnLine { get; set; }
}
