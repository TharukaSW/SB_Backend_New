using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Inventory;

/// <summary>Manual correction of stock after a physical count, in or out, with a reason.</summary>
public class StockAdjustment : SoftDeletableEntity
{
    public string AdjustmentNo { get; set; } = null!;
    public DateOnly AdjustmentDate { get; set; }
    public StockAdjustmentDirection Direction { get; set; }
    public long AdjustmentReasonId { get; set; }
    public string? Remarks { get; set; }

    public decimal TotalValue { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateTime? SubmittedOn { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }

    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }

    public AdjustmentReason AdjustmentReason { get; set; } = null!;
    public ICollection<StockAdjustmentLine> Lines { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.StockAdjustment;
}

public class StockAdjustmentLine : BaseEntity
{
    public long StockAdjustmentId { get; set; }
    public int LineNo { get; set; }
    public long ItemId { get; set; }

    /// <summary>System quantity at the moment the count was entered, kept for the variance report.</summary>
    public decimal SystemQuantity { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
    public string? Remarks { get; set; }

    public StockAdjustment StockAdjustment { get; set; } = null!;
    public Item Item { get; set; } = null!;
}
