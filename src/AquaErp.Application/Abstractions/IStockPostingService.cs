using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Application.Abstractions;

/// <summary>A single item movement to be written to the ledger.</summary>
public sealed record StockMovementRequest(
    long ItemId,
    StockMovementType MovementType,
    decimal QuantityIn,
    decimal QuantityOut,
    /// <summary>Cost per unit for inbound movements. Ignored for outbound, which use the running average.</summary>
    decimal UnitCost,
    string? BatchNo = null,
    long? SourceLineId = null,
    string? Remarks = null);

/// <summary>The cost the ledger actually applied to one outbound movement.</summary>
public sealed record StockPostingLineResult(long ItemId, long? SourceLineId, decimal UnitCost, decimal TotalCost);

public sealed record StockPostingResult(IReadOnlyList<StockPostingLineResult> Lines, decimal TotalCost);

/// <summary>
/// The single writer of stock. Every document routes through here so that the ledger,
/// the running balance and the weighted average cost can never disagree.
///
/// Inbound movements recompute the average as (existing value + incoming value) divided by
/// the new quantity. Outbound movements are valued at the average in force at that moment,
/// which is returned to the caller so the document can store its own cost of sale.
/// </summary>
public interface IStockPostingService
{
    Task<Result<StockPostingResult>> PostAsync(
        TransactionTypeCode sourceType,
        long documentId,
        string documentNo,
        DateTime movementDate,
        IReadOnlyList<StockMovementRequest> movements,
        CancellationToken ct = default);

    /// <summary>Writes the exact inverse of everything a document posted, used when it is cancelled.</summary>
    Task<Result> ReverseAsync(
        TransactionTypeCode sourceType,
        long documentId,
        string documentNo,
        DateTime reversalDate,
        CancellationToken ct = default);

    /// <summary>Confirms every item has enough free stock before a document is allowed to post.</summary>
    Task<Result> CheckAvailabilityAsync(
        IReadOnlyList<(long ItemId, decimal Quantity)> requirements,
        CancellationToken ct = default);

    Task<decimal> GetAverageCostAsync(long itemId, CancellationToken ct = default);
}
