using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Inventory;

public record StockBalanceDto(
    long ItemId,
    string ItemCode,
    string ItemName,
    string? CategoryName,
    string UnitName,
    int ItemType,
    string ItemTypeName,
    decimal QuantityOnHand,
    decimal ReservedQuantity,
    decimal AvailableQuantity,
    decimal AverageCost,
    decimal TotalValue,
    decimal ReorderLevel,
    /// <summary>True when the item is at or below its reorder level, for the low stock highlight.</summary>
    bool IsBelowReorder,
    DateTime? LastMovementOn);

public class StockBalanceQuery : QueryParameters
{
    public long? CategoryId { get; set; }
    public int? ItemType { get; set; }
    public bool? BelowReorderOnly { get; set; }
    /// <summary>Hides items with nothing on hand, which is usually what a stock enquiry wants.</summary>
    public bool? WithStockOnly { get; set; }
}

public record StockLedgerDto(
    long Id,
    DateTime MovementDate,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    int MovementType,
    string MovementTypeName,
    int SourceTransactionType,
    string SourceTransactionName,
    long SourceDocumentId,
    string SourceDocumentNo,
    decimal QuantityIn,
    decimal QuantityOut,
    decimal UnitCost,
    decimal ValueIn,
    decimal ValueOut,
    decimal BalanceQuantity,
    decimal BalanceValue,
    decimal AverageCost,
    string? BatchNo,
    string? Remarks);

public class StockLedgerQuery : QueryParameters
{
    public long? ItemId { get; set; }
    public long? CategoryId { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public int? MovementType { get; set; }
    public int? SourceTransactionType { get; set; }
}

public record StockAdjustmentListDto(
    long Id,
    string AdjustmentNo,
    DateOnly AdjustmentDate,
    int Direction,
    string DirectionName,
    string ReasonName,
    decimal TotalValue,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record StockAdjustmentDetailDto(
    long Id,
    string AdjustmentNo,
    DateOnly AdjustmentDate,
    int Direction,
    string DirectionName,
    long AdjustmentReasonId,
    string ReasonName,
    string? Remarks,
    decimal TotalValue,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    IReadOnlyList<StockAdjustmentLineDto> Lines,
    ApprovalStatusDto? Approval);

public record StockAdjustmentLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal SystemQuantity,
    decimal Quantity,
    decimal UnitCost,
    decimal LineTotal,
    string? Remarks);

public record SaveStockAdjustmentRequest(
    DateOnly AdjustmentDate,
    int Direction,
    long AdjustmentReasonId,
    string? Remarks,
    IReadOnlyList<SaveStockAdjustmentLineRequest> Lines);

public record SaveStockAdjustmentLineRequest(
    long ItemId,
    decimal Quantity,
    /// <summary>Only used for inbound adjustments; outbound uses the running average.</summary>
    decimal UnitCost,
    string? Remarks);

public class StockAdjustmentQuery : DocumentQueryParameters
{
    public int? Direction { get; set; }
    public long? AdjustmentReasonId { get; set; }
}
