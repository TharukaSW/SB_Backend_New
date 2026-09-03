using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Production;

/// <summary>
/// One bottling run. Consumption lines are seeded from the bill of material and then
/// corrected to what was actually used, so the variance between planned and actual cost
/// is visible rather than absorbed silently.
/// </summary>
public class ProductionOrder : SoftDeletableEntity
{
    public string ProductionNo { get; set; } = null!;
    public DateOnly ProductionDate { get; set; }
    public long ItemId { get; set; }
    public long? BillOfMaterialId { get; set; }

    public decimal PlannedQuantity { get; set; }
    public decimal ProducedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }

    public string? ShiftName { get; set; }
    public string? Supervisor { get; set; }
    public string? Remarks { get; set; }

    /// <summary>Total value of components consumed. Becomes the unit cost of the output.</summary>
    public decimal TotalConsumptionCost { get; set; }
    public decimal OutputUnitCost { get; set; }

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

    public Item Item { get; set; } = null!;
    public BillOfMaterial? BillOfMaterial { get; set; }
    public ICollection<ProductionConsumption> Consumptions { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.Production;
}

public class ProductionConsumption : BaseEntity
{
    public long ProductionOrderId { get; set; }
    public int LineNo { get; set; }
    public long ComponentItemId { get; set; }

    /// <summary>Quantity the bill of material called for, kept alongside the actual for variance.</summary>
    public decimal PlannedQuantity { get; set; }
    public decimal ActualQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineCost { get; set; }
    public string? BatchNo { get; set; }
    public string? Remarks { get; set; }

    public decimal VarianceQuantity => ActualQuantity - PlannedQuantity;

    public ProductionOrder ProductionOrder { get; set; } = null!;
    public Item ComponentItem { get; set; } = null!;
}
