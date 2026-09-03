using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Inventory;

/// <summary>
/// Append only movement history. Every posting writes one row per item, and each row
/// carries the running balance and running average cost as at that movement. That makes
/// the item movement report a straight read with no recomputation, and it lets any
/// discrepancy be traced to the exact document that caused it.
/// </summary>
public class StockLedger : BaseEntity
{
    public DateTime MovementDate { get; set; }
    public long ItemId { get; set; }
    public StockMovementType MovementType { get; set; }

    public TransactionTypeCode SourceTransactionType { get; set; }
    public long SourceDocumentId { get; set; }
    public string SourceDocumentNo { get; set; } = null!;
    public long? SourceLineId { get; set; }

    public decimal QuantityIn { get; set; }
    public decimal QuantityOut { get; set; }
    public decimal UnitCost { get; set; }
    public decimal ValueIn { get; set; }
    public decimal ValueOut { get; set; }

    /// <summary>Item balance immediately after this movement.</summary>
    public decimal BalanceQuantity { get; set; }
    public decimal BalanceValue { get; set; }
    public decimal AverageCost { get; set; }

    public string? BatchNo { get; set; }
    public string? Remarks { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime CreatedOn { get; set; }

    public Item Item { get; set; } = null!;
}
