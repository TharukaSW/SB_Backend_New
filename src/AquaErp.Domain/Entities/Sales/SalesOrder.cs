using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Sales;

/// <summary>
/// Customer order for finished goods. Bottling plants trade in returnable containers, so
/// the order also records containers issued and taken back and charges only the net.
/// </summary>
public class SalesOrder : SoftDeletableEntity
{
    public string OrderNo { get; set; } = null!;
    public DateOnly OrderDate { get; set; }
    public long CustomerId { get; set; }
    public DateOnly? RequiredDate { get; set; }
    public string? CustomerReferenceNo { get; set; }
    public string? Remarks { get; set; }

    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetTotal { get; set; }

    /// <summary>Empty containers collected from the customer on this order.</summary>
    public int ContainersReceived { get; set; }
    /// <summary>Filled containers issued to the customer.</summary>
    public int ContainersIssued { get; set; }
    public decimal ContainerDeposit { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateTime? SubmittedOn { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTime? CancelledOn { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    public Customer Customer { get; set; } = null!;
    public ICollection<SalesOrderLine> Lines { get; set; } = [];
    public ICollection<Dispatch> Dispatches { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.SalesOrder;
}

public class SalesOrderLine : BaseEntity
{
    public long SalesOrderId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }

    public decimal Quantity { get; set; }
    public decimal DispatchedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal TaxPercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }

    public decimal PendingQuantity => Quantity - DispatchedQuantity;

    public SalesOrder SalesOrder { get; set; } = null!;
    public Item Item { get; set; } = null!;
    public TaxCode? TaxCode { get; set; }
}
