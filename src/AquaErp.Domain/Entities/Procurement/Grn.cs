using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Procurement;

/// <summary>
/// Goods received note. When PurchaseOrderId is set the GRN is matched line by line against
/// the order. A direct GRN (IsDirect) has no order behind it and captures its own prices,
/// which is why it needs its own approval chain and its own GL mapping check.
/// </summary>
public class Grn : SoftDeletableEntity
{
    public string GrnNo { get; set; } = null!;
    public DateOnly GrnDate { get; set; }
    public long SupplierId { get; set; }

    public long? PurchaseOrderId { get; set; }
    /// <summary>True when goods were received without a preceding purchase order.</summary>
    public bool IsDirect { get; set; }

    public string? SupplierInvoiceNo { get; set; }
    public DateOnly? SupplierInvoiceDate { get; set; }
    public string? DeliveryNoteNo { get; set; }
    public string? VehicleNo { get; set; }
    public string? Remarks { get; set; }

    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal OtherCharges { get; set; }
    public decimal NetTotal { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateTime? SubmittedOn { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTime? CancelledOn { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>Set once stock and GL have been posted, so posting can never run twice.</summary>
    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }

    public Supplier Supplier { get; set; } = null!;
    public PurchaseOrder? PurchaseOrder { get; set; }
    public ICollection<GrnLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => IsDirect
        ? TransactionTypeCode.DirectGrn
        : TransactionTypeCode.Grn;
}

public class GrnLine : BaseEntity
{
    public long GrnId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }
    /// <summary>Null on a direct GRN. Otherwise the order line this receipt satisfies.</summary>
    public long? PurchaseOrderLineId { get; set; }

    /// <summary>Copied from the order line so a short delivery is visible on the document.</summary>
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    /// <summary>Free of charge quantity. Adds stock at zero cost and dilutes the average.</summary>
    public decimal FreeQuantity { get; set; }
    /// <summary>Quantity already sent back to the supplier, rolled up from supplier returns.</summary>
    public decimal ReturnedQuantity { get; set; }

    public decimal UnitCost { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal TaxPercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }

    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? Remarks { get; set; }

    public decimal ReturnableQuantity => ReceivedQuantity + FreeQuantity - ReturnedQuantity;

    public Grn Grn { get; set; } = null!;
    public Item Item { get; set; } = null!;
    public PurchaseOrderLine? PurchaseOrderLine { get; set; }
    public TaxCode? TaxCode { get; set; }
}
