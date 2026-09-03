using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Procurement;

/// <summary>
/// Covers both flows. A normal PO is raised, approved, then received against by a GRN.
/// A direct PO (IsDirect) is a same-visit purchase that is approved and received in one
/// step, so it still leaves a full paper trail without a separate ordering cycle.
/// </summary>
public class PurchaseOrder : SoftDeletableEntity
{
    public string PoNo { get; set; } = null!;
    public DateOnly PoDate { get; set; }
    public long SupplierId { get; set; }

    /// <summary>True for a direct purchase order, which auto-generates its GRN on approval.</summary>
    public bool IsDirect { get; set; }

    public DateOnly? ExpectedDeliveryDate { get; set; }
    public long? PaymentTermId { get; set; }
    public string? SupplierReferenceNo { get; set; }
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

    public Supplier Supplier { get; set; } = null!;
    public PaymentTerm? PaymentTerm { get; set; }
    public ICollection<PurchaseOrderLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => IsDirect
        ? TransactionTypeCode.DirectPurchaseOrder
        : TransactionTypeCode.PurchaseOrder;
}

public class PurchaseOrderLine : BaseEntity
{
    public long PurchaseOrderId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }

    public decimal Quantity { get; set; }
    /// <summary>Rolled up from GRN lines. Drives the partially received state and closing.</summary>
    public decimal ReceivedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal TaxPercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public string? Remarks { get; set; }

    public decimal PendingQuantity => Quantity - ReceivedQuantity;

    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public Item Item { get; set; } = null!;
    public TaxCode? TaxCode { get; set; }
}
