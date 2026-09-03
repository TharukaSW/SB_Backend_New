using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Production;

public record BomListDto(
    long Id,
    long ItemId,
    string ItemCode,
    string ItemName,
    string Version,
    decimal BatchQuantity,
    int ComponentCount,
    /// <summary>Cost of one batch at today's average component costs.</summary>
    decimal EstimatedBatchCost,
    bool IsActive);

public record BomDetailDto(
    long Id,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    string Version,
    decimal BatchQuantity,
    string? Remarks,
    bool IsActive,
    decimal EstimatedBatchCost,
    IReadOnlyList<BomLineDto> Lines);

public record BomLineDto(
    long Id,
    int LineNo,
    long ComponentItemId,
    string ComponentCode,
    string ComponentName,
    string UnitName,
    decimal Quantity,
    decimal WastagePercent,
    /// <summary>Quantity including expected wastage, which is what a run actually plans for.</summary>
    decimal EffectiveQuantity,
    decimal UnitCost,
    decimal LineCost,
    decimal AvailableQuantity,
    string? Remarks);

public record SaveBomRequest(
    long ItemId,
    string Version,
    decimal BatchQuantity,
    string? Remarks,
    bool IsActive,
    IReadOnlyList<SaveBomLineRequest> Lines);

public record SaveBomLineRequest(
    long ComponentItemId,
    decimal Quantity,
    decimal WastagePercent,
    string? Remarks);

public record ProductionOrderListDto(
    long Id,
    string ProductionNo,
    DateOnly ProductionDate,
    long ItemId,
    string ItemCode,
    string ItemName,
    decimal PlannedQuantity,
    decimal ProducedQuantity,
    decimal ScrapQuantity,
    string? ShiftName,
    decimal TotalConsumptionCost,
    decimal OutputUnitCost,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record ProductionOrderDetailDto(
    long Id,
    string ProductionNo,
    DateOnly ProductionDate,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    long? BillOfMaterialId,
    string? BomVersion,
    decimal PlannedQuantity,
    decimal ProducedQuantity,
    decimal ScrapQuantity,
    string? ShiftName,
    string? Supervisor,
    string? Remarks,
    decimal TotalConsumptionCost,
    decimal OutputUnitCost,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    string? CancelReason,
    IReadOnlyList<ProductionConsumptionDto> Consumptions,
    ApprovalStatusDto? Approval);

public record ProductionConsumptionDto(
    long Id,
    int LineNo,
    long ComponentItemId,
    string ComponentCode,
    string ComponentName,
    string UnitName,
    decimal PlannedQuantity,
    decimal ActualQuantity,
    decimal VarianceQuantity,
    decimal UnitCost,
    decimal LineCost,
    decimal AvailableQuantity,
    string? BatchNo,
    string? Remarks);

public record SaveProductionOrderRequest(
    DateOnly ProductionDate,
    long ItemId,
    long? BillOfMaterialId,
    decimal PlannedQuantity,
    decimal ProducedQuantity,
    decimal ScrapQuantity,
    string? ShiftName,
    string? Supervisor,
    string? Remarks,
    IReadOnlyList<SaveProductionConsumptionRequest> Consumptions);

public record SaveProductionConsumptionRequest(
    long ComponentItemId,
    decimal PlannedQuantity,
    decimal ActualQuantity,
    string? BatchNo,
    string? Remarks);

public class ProductionOrderQuery : DocumentQueryParameters
{
    public long? ItemId { get; set; }
    public string? ShiftName { get; set; }
}

/// <summary>
/// Component requirement worked out from a bill of material for a target output, so the entry
/// screen can pre-fill a run and show shortages before anyone starts the line.
/// </summary>
public record BomExplosionDto(
    long ItemId,
    string ItemName,
    decimal TargetQuantity,
    decimal EstimatedCost,
    bool HasShortage,
    IReadOnlyList<BomExplosionLineDto> Components);

public record BomExplosionLineDto(
    long ComponentItemId,
    string ComponentCode,
    string ComponentName,
    string UnitName,
    decimal RequiredQuantity,
    decimal AvailableQuantity,
    decimal ShortfallQuantity,
    decimal UnitCost,
    decimal LineCost);
