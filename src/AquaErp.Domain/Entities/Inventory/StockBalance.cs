using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;

namespace AquaErp.Domain.Entities.Inventory;

/// <summary>
/// Current position per item, kept in step with the ledger inside the same transaction.
/// Holding it separately keeps every stock check a single row read instead of a scan.
/// </summary>
public class StockBalance : BaseEntity
{
    public long ItemId { get; set; }
    public decimal QuantityOnHand { get; set; }
    /// <summary>Quantity committed to approved sales orders but not yet dispatched.</summary>
    public decimal ReservedQuantity { get; set; }
    public decimal AverageCost { get; set; }
    public decimal TotalValue { get; set; }
    public DateTime? LastMovementOn { get; set; }
    public DateTime UpdatedOn { get; set; }

    public decimal AvailableQuantity => QuantityOnHand - ReservedQuantity;

    public Item Item { get; set; } = null!;
}
