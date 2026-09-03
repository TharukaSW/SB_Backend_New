using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Sales;

/// <summary>
/// Physical delivery against a sales order. This is the document that moves stock out and
/// recognises cost of goods sold; the order alone never touches the ledger.
/// </summary>
public class Dispatch : SoftDeletableEntity
{
    public string DispatchNo { get; set; } = null!;
    public DateOnly DispatchDate { get; set; }
    public long SalesOrderId { get; set; }
    public long CustomerId { get; set; }

    public string? VehicleNo { get; set; }
    public string? DriverName { get; set; }
    public string? RouteName { get; set; }
    public string? Remarks { get; set; }

    public decimal TotalValue { get; set; }
    public decimal TotalCost { get; set; }

    public int ContainersIssued { get; set; }
    public int ContainersReturned { get; set; }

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

    public SalesOrder SalesOrder { get; set; } = null!;
    public Customer Customer { get; set; } = null!;
    public ICollection<DispatchLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.Dispatch;
}

public class DispatchLine : BaseEntity
{
    public long DispatchId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }
    public long? SalesOrderLineId { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>Weighted average cost at dispatch time, frozen here for margin reporting.</summary>
    public decimal UnitCost { get; set; }
    public decimal LineCost { get; set; }
    public string? BatchNo { get; set; }

    public Dispatch Dispatch { get; set; } = null!;
    public Item Item { get; set; } = null!;
    public SalesOrderLine? SalesOrderLine { get; set; }
}
