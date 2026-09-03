using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Masters;

/// <summary>
/// The single item master. ItemType separates purchasables from finished goods, and
/// IsProductionItem marks the items a production run may consume or produce.
/// Costing is weighted average, held on StockBalance.
/// </summary>
public class Item : SoftDeletableEntity
{
    public string ItemCode { get; set; } = null!;
    public string ItemName { get; set; } = null!;
    public string? Description { get; set; }
    public ItemType ItemType { get; set; }

    /// <summary>Marks the item as usable in production, as a component or as an output.</summary>
    public bool IsProductionItem { get; set; }
    /// <summary>Finished goods are sellable; raw materials normally are not.</summary>
    public bool IsSellable { get; set; }
    public bool IsPurchasable { get; set; } = true;
    /// <summary>Stock is tracked and valued. False for services.</summary>
    public bool IsStockItem { get; set; } = true;

    public long? CategoryId { get; set; }
    public long UnitId { get; set; }
    public long? TaxCodeId { get; set; }

    public decimal ReorderLevel { get; set; }
    public decimal StandardCost { get; set; }
    public decimal SellingPrice { get; set; }

    /// <summary>Bottling specific: nominal volume in litres, used on capacity reports.</summary>
    public decimal? VolumeLitres { get; set; }
    /// <summary>Bottling specific: returnable containers are charged and credited back on return.</summary>
    public bool IsReturnableContainer { get; set; }

    public string? Barcode { get; set; }
    public bool IsActive { get; set; } = true;

    public ItemCategory? Category { get; set; }
    public Unit Unit { get; set; } = null!;
    public TaxCode? TaxCode { get; set; }
}
