using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Inventory;
using AquaErp.Domain.Enums;
using AquaErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Services;

/// <summary>
/// The only component that writes stock.
///
/// Balances are taken under an update lock in a stable item order, so two documents touching
/// the same items serialise instead of deadlocking. Each movement recomputes the weighted
/// average and stamps the resulting running balance onto the ledger row, which is what lets
/// the item movement report be a plain read and lets any drift be traced to one document.
/// </summary>
public sealed class StockPostingService(
    AquaErpDbContext db,
    ICurrentUser currentUser,
    IDateTimeProvider clock) : IStockPostingService
{
    public async Task<Result<StockPostingResult>> PostAsync(
        TransactionTypeCode sourceType,
        long documentId,
        string documentNo,
        DateTime movementDate,
        IReadOnlyList<StockMovementRequest> movements,
        CancellationToken ct = default)
    {
        if (movements.Count == 0)
        {
            return Result<StockPostingResult>.Success(new StockPostingResult([], 0));
        }

        var itemIds = movements.Select(m => m.ItemId).Distinct().OrderBy(id => id).ToList();
        var balances = await LoadBalancesForUpdateAsync(itemIds, ct);

        var results = new List<StockPostingLineResult>(movements.Count);
        var shortages = new List<string>();
        decimal totalCost = 0;

        foreach (var movement in movements)
        {
            var balance = balances[movement.ItemId];

            if (movement.QuantityIn > 0)
            {
                ApplyInbound(balance, movement, out var appliedCost);
                results.Add(new StockPostingLineResult(movement.ItemId, movement.SourceLineId, appliedCost,
                    Round(appliedCost * movement.QuantityIn)));
                totalCost += Round(appliedCost * movement.QuantityIn);
            }
            else if (movement.QuantityOut > 0)
            {
                if (balance.QuantityOnHand < movement.QuantityOut)
                {
                    var name = await db.Items.Where(i => i.Id == movement.ItemId)
                        .Select(i => i.ItemCode + " " + i.ItemName).FirstOrDefaultAsync(ct);
                    shortages.Add(
                        $"{name}: on hand {balance.QuantityOnHand:N3}, required {movement.QuantityOut:N3}");
                    continue;
                }

                var cost = ApplyOutbound(balance, movement);
                results.Add(new StockPostingLineResult(movement.ItemId, movement.SourceLineId, cost,
                    Round(cost * movement.QuantityOut)));
                totalCost += Round(cost * movement.QuantityOut);
            }
            else
            {
                continue;
            }

            balance.LastMovementOn = movementDate;
            balance.UpdatedOn = clock.UtcNow;

            db.StockLedgers.Add(new StockLedger
            {
                MovementDate = movementDate,
                ItemId = movement.ItemId,
                MovementType = movement.MovementType,
                SourceTransactionType = sourceType,
                SourceDocumentId = documentId,
                SourceDocumentNo = documentNo,
                SourceLineId = movement.SourceLineId,
                QuantityIn = movement.QuantityIn,
                QuantityOut = movement.QuantityOut,
                UnitCost = results[^1].UnitCost,
                ValueIn = Round(results[^1].UnitCost * movement.QuantityIn),
                ValueOut = Round(results[^1].UnitCost * movement.QuantityOut),
                BalanceQuantity = balance.QuantityOnHand,
                BalanceValue = balance.TotalValue,
                AverageCost = balance.AverageCost,
                BatchNo = movement.BatchNo,
                Remarks = movement.Remarks,
                CreatedBy = currentUser.UserId,
                CreatedOn = clock.UtcNow
            });
        }

        if (shortages.Count > 0)
        {
            return Result<StockPostingResult>.Fail("INSUFFICIENT_STOCK",
                "One or more items do not have enough stock.", shortages);
        }

        await db.SaveChangesAsync(ct);
        return Result<StockPostingResult>.Success(new StockPostingResult(results, Round(totalCost)));
    }

    /// <summary>
    /// Weighted average: new value is existing value plus incoming value, divided by the new
    /// quantity. Free goods arrive at zero cost and correctly dilute the average.
    /// </summary>
    private static void ApplyInbound(StockBalance balance, StockMovementRequest movement, out decimal appliedCost)
    {
        appliedCost = movement.UnitCost;

        var incomingValue = Round(movement.UnitCost * movement.QuantityIn);
        var newQuantity = balance.QuantityOnHand + movement.QuantityIn;
        var newValue = balance.TotalValue + incomingValue;

        balance.QuantityOnHand = newQuantity;
        balance.TotalValue = Round(newValue);
        balance.AverageCost = newQuantity > 0 ? Round(newValue / newQuantity) : movement.UnitCost;
    }

    /// <summary>
    /// Outbound is valued at the average in force right now. The caller receives that figure so
    /// the document can freeze its own cost of sale rather than re-deriving it later.
    /// </summary>
    private static decimal ApplyOutbound(StockBalance balance, StockMovementRequest movement)
    {
        // A supplier return is priced at the original receipt cost, which the caller supplies.
        var cost = movement.MovementType == StockMovementType.SupplierReturnOut && movement.UnitCost > 0
            ? movement.UnitCost
            : balance.AverageCost;

        var outValue = Round(cost * movement.QuantityOut);

        balance.QuantityOnHand -= movement.QuantityOut;
        balance.TotalValue = Round(balance.TotalValue - outValue);

        // Guard against a negative residual value from rounding on the last unit out.
        if (balance.QuantityOnHand <= 0)
        {
            balance.QuantityOnHand = Math.Max(0, balance.QuantityOnHand);
            balance.TotalValue = 0;
        }
        else if (balance.TotalValue < 0)
        {
            balance.TotalValue = 0;
            balance.AverageCost = 0;
        }

        return cost;
    }

    public async Task<Result> ReverseAsync(
        TransactionTypeCode sourceType,
        long documentId,
        string documentNo,
        DateTime reversalDate,
        CancellationToken ct = default)
    {
        var original = await db.StockLedgers
            .Where(l => l.SourceTransactionType == sourceType && l.SourceDocumentId == documentId)
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        if (original.Count == 0)
        {
            return Result.Success();
        }

        // Reverse each movement at the cost it was originally posted at, so the reversal is
        // exact rather than approximated at today's average.
        var reversals = original.Select(l => new StockMovementRequest(
            l.ItemId,
            l.MovementType,
            QuantityIn: l.QuantityOut,
            QuantityOut: l.QuantityIn,
            UnitCost: l.UnitCost,
            BatchNo: l.BatchNo,
            SourceLineId: l.SourceLineId,
            Remarks: $"Reversal of {documentNo}")).ToList();

        var result = await PostAsync(sourceType, documentId, $"{documentNo}-REV", reversalDate, reversals, ct);
        return result.IsSuccess
            ? Result.Success()
            : Result.Fail(result.ErrorCode!, result.ErrorMessage!, result.Details);
    }

    public async Task<Result> CheckAvailabilityAsync(
        IReadOnlyList<(long ItemId, decimal Quantity)> requirements, CancellationToken ct = default)
    {
        if (requirements.Count == 0) return Result.Success();

        // Several lines may hit the same item; check the total, not each line in isolation.
        var required = requirements
            .GroupBy(r => r.ItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var itemIds = required.Keys.ToList();

        var stock = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .Select(b => new { b.ItemId, b.QuantityOnHand, b.ReservedQuantity })
            .ToDictionaryAsync(b => b.ItemId, ct);

        var names = await db.Items
            .Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, Label = i.ItemCode + " " + i.ItemName })
            .ToDictionaryAsync(i => i.Id, i => i.Label, ct);

        var shortages = new List<string>();
        foreach (var (itemId, quantity) in required)
        {
            var available = stock.TryGetValue(itemId, out var b) ? b.QuantityOnHand - b.ReservedQuantity : 0;
            if (available < quantity)
            {
                var label = names.GetValueOrDefault(itemId, $"Item {itemId}");
                shortages.Add($"{label}: available {available:N3}, required {quantity:N3}");
            }
        }

        return shortages.Count == 0
            ? Result.Success()
            : Result.Fail("INSUFFICIENT_STOCK", "One or more items do not have enough stock.", shortages);
    }

    public async Task<decimal> GetAverageCostAsync(long itemId, CancellationToken ct = default)
    {
        var average = await db.StockBalances
            .Where(b => b.ItemId == itemId)
            .Select(b => (decimal?)b.AverageCost)
            .FirstOrDefaultAsync(ct);

        if (average is > 0) return average.Value;

        // Nothing has moved yet, so fall back to the standard cost on the item master.
        return await db.Items
            .Where(i => i.Id == itemId)
            .Select(i => i.StandardCost)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Loads or creates a balance row per item, locked for update. Ordering by item id gives
    /// every caller the same lock order, which is what prevents deadlocks between documents.
    /// </summary>
    private async Task<Dictionary<long, StockBalance>> LoadBalancesForUpdateAsync(
        List<long> itemIds, CancellationToken ct)
    {
        var idList = string.Join(",", itemIds);

        var existing = await db.StockBalances
            .FromSqlRaw(
                $"SELECT * FROM StockBalances WITH (UPDLOCK, ROWLOCK) WHERE ItemId IN ({idList}) ORDER BY ItemId")
            .ToListAsync(ct);

        var map = existing.ToDictionary(b => b.ItemId);

        foreach (var itemId in itemIds.Where(id => !map.ContainsKey(id)))
        {
            var created = new StockBalance
            {
                ItemId = itemId,
                QuantityOnHand = 0,
                AverageCost = 0,
                TotalValue = 0,
                UpdatedOn = clock.UtcNow
            };
            db.StockBalances.Add(created);
            map[itemId] = created;
        }

        return map;
    }

    private static decimal Round(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
