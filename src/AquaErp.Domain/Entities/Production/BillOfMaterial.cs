using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;

namespace AquaErp.Domain.Entities.Production;

/// <summary>
/// Recipe for one finished good, versioned so an old production run can still be explained
/// after the recipe changes. Only one version per item may be active at a time.
/// </summary>
public class BillOfMaterial : AuditableEntity
{
    public long ItemId { get; set; }
    public string Version { get; set; } = "1";
    /// <summary>Output quantity the component quantities are expressed against.</summary>
    public decimal BatchQuantity { get; set; } = 1;
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;

    public Item Item { get; set; } = null!;
    public ICollection<BillOfMaterialLine> Lines { get; set; } = [];
}

public class BillOfMaterialLine : BaseEntity
{
    public long BillOfMaterialId { get; set; }
    public int LineNo { get; set; }
    public long ComponentItemId { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>Expected loss percentage, added on top of the nominal quantity when a run is planned.</summary>
    public decimal WastagePercent { get; set; }
    public string? Remarks { get; set; }

    public BillOfMaterial BillOfMaterial { get; set; } = null!;
    public Item ComponentItem { get; set; } = null!;
}
