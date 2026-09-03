using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Inventory;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Inventory;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Inventory;

public interface IInventoryService
{
    Task<PagedResult<StockBalanceDto>> GetBalancesAsync(StockBalanceQuery query, CancellationToken ct = default);
    Task<PagedResult<StockLedgerDto>> GetLedgerAsync(StockLedgerQuery query, CancellationToken ct = default);
    Task<decimal> GetTotalStockValueAsync(CancellationToken ct = default);
}

public interface IStockAdjustmentService
{
    Task<PagedResult<StockAdjustmentListDto>> GetPagedAsync(StockAdjustmentQuery query, CancellationToken ct = default);
    Task<StockAdjustmentDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveStockAdjustmentRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveStockAdjustmentRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
}

/// <summary>Read side of inventory: current positions and the movement history behind them.</summary>
public sealed class InventoryService(IApplicationDbContext db) : IInventoryService
{
    public async Task<PagedResult<StockBalanceDto>> GetBalancesAsync(
        StockBalanceQuery query, CancellationToken ct = default)
    {
        // Driven from the item master rather than the balance table, so an item that has never
        // moved still appears with a zero position instead of vanishing from the enquiry.
        var source = from item in db.Items.AsNoTracking().Where(i => i.IsStockItem)
                     join balance in db.StockBalances.AsNoTracking()
                         on item.Id equals balance.ItemId into balances
                     from balance in balances.DefaultIfEmpty()
                     select new { item, balance };

        if (query.CategoryId is { } categoryId) source = source.Where(x => x.item.CategoryId == categoryId);
        if (query.ItemType is { } itemType) source = source.Where(x => (int)x.item.ItemType == itemType);
        if (query.IsActive is { } active) source = source.Where(x => x.item.IsActive == active);

        if (query.WithStockOnly == true)
        {
            source = source.Where(x => x.balance != null && x.balance.QuantityOnHand != 0);
        }

        if (query.BelowReorderOnly == true)
        {
            source = source.Where(x => x.item.ReorderLevel > 0
                                       && (x.balance == null || x.balance.QuantityOnHand <= x.item.ReorderLevel));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(x => x.item.ItemCode.Contains(term) || x.item.ItemName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(x => x.item.ItemCode)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(x => new StockBalanceDto(
                x.item.Id, x.item.ItemCode, x.item.ItemName,
                x.item.Category != null ? x.item.Category.Name : null,
                x.item.Unit.Name, (int)x.item.ItemType, x.item.ItemType.ToString(),
                x.balance != null ? x.balance.QuantityOnHand : 0,
                x.balance != null ? x.balance.ReservedQuantity : 0,
                x.balance != null ? x.balance.QuantityOnHand - x.balance.ReservedQuantity : 0,
                x.balance != null ? x.balance.AverageCost : 0,
                x.balance != null ? x.balance.TotalValue : 0,
                x.item.ReorderLevel,
                x.item.ReorderLevel > 0 && (x.balance == null || x.balance.QuantityOnHand <= x.item.ReorderLevel),
                x.balance != null ? x.balance.LastMovementOn : null))
            .ToListAsync(ct);

        return PagedResult<StockBalanceDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<PagedResult<StockLedgerDto>> GetLedgerAsync(
        StockLedgerQuery query, CancellationToken ct = default)
    {
        var source = db.StockLedgers.AsNoTracking();

        if (query.ItemId is { } itemId) source = source.Where(l => l.ItemId == itemId);
        if (query.CategoryId is { } categoryId) source = source.Where(l => l.Item.CategoryId == categoryId);
        if (query.MovementType is { } movementType) source = source.Where(l => (int)l.MovementType == movementType);
        if (query.SourceTransactionType is { } sourceType)
            source = source.Where(l => (int)l.SourceTransactionType == sourceType);

        if (query.FromDate is { } from)
        {
            var fromUtc = from.ToDateTime(TimeOnly.MinValue);
            source = source.Where(l => l.MovementDate >= fromUtc);
        }

        if (query.ToDate is { } to)
        {
            var toUtc = to.ToDateTime(TimeOnly.MaxValue);
            source = source.Where(l => l.MovementDate <= toUtc);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(l =>
                l.SourceDocumentNo.Contains(term) ||
                l.Item.ItemCode.Contains(term) ||
                l.Item.ItemName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(l => l.MovementDate).ThenByDescending(l => l.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(l => new StockLedgerDto(
                l.Id, l.MovementDate, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                (int)l.MovementType, l.MovementType.ToString(),
                (int)l.SourceTransactionType, l.SourceTransactionType.ToString(),
                l.SourceDocumentId, l.SourceDocumentNo,
                l.QuantityIn, l.QuantityOut, l.UnitCost, l.ValueIn, l.ValueOut,
                l.BalanceQuantity, l.BalanceValue, l.AverageCost, l.BatchNo, l.Remarks))
            .ToListAsync(ct);

        return PagedResult<StockLedgerDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<decimal> GetTotalStockValueAsync(CancellationToken ct = default)
        => await db.StockBalances.SumAsync(b => b.TotalValue, ct);
}

/// <summary>
/// Manual stock corrections after a physical count. The system quantity is captured on the
/// line at entry time so the variance between what the system thought and what was counted
/// stays visible after the adjustment has been applied.
/// </summary>
public sealed class StockAdjustmentService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IStockAdjustmentService
{
    private const TransactionTypeCode Type = TransactionTypeCode.StockAdjustment;

    public async Task<PagedResult<StockAdjustmentListDto>> GetPagedAsync(
        StockAdjustmentQuery query, CancellationToken ct = default)
    {
        var source = db.StockAdjustments.AsNoTracking();

        if (query.Direction is { } direction) source = source.Where(a => (int)a.Direction == direction);
        if (query.AdjustmentReasonId is { } reasonId) source = source.Where(a => a.AdjustmentReasonId == reasonId);
        if (query.Status is { } status) source = source.Where(a => (int)a.Status == status);
        if (query.FromDate is { } from) source = source.Where(a => a.AdjustmentDate >= from);
        if (query.ToDate is { } to) source = source.Where(a => a.AdjustmentDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(a => a.AdjustmentNo.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(a => a.AdjustmentDate).ThenByDescending(a => a.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(a => new StockAdjustmentListDto(
                a.Id, a.AdjustmentNo, a.AdjustmentDate,
                (int)a.Direction, a.Direction.ToString(), a.AdjustmentReason.Name,
                a.TotalValue, (int)a.Status, a.Status.ToString(), a.IsPosted, a.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<StockAdjustmentListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<StockAdjustmentDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new
            {
                a.Id, a.AdjustmentNo, a.AdjustmentDate, a.Direction, a.AdjustmentReasonId,
                ReasonName = a.AdjustmentReason.Name,
                a.Remarks, a.TotalValue, a.Status, a.IsPosted, a.PostedOn, a.JournalEntryId,
                Lines = a.Lines.OrderBy(l => l.LineNo).Select(l => new StockAdjustmentLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.SystemQuantity, l.Quantity, l.UnitCost, l.LineTotal, l.Remarks)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (adjustment is null) return null;

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new StockAdjustmentDetailDto(
            adjustment.Id, adjustment.AdjustmentNo, adjustment.AdjustmentDate,
            (int)adjustment.Direction, adjustment.Direction.ToString(),
            adjustment.AdjustmentReasonId, adjustment.ReasonName, adjustment.Remarks,
            adjustment.TotalValue, (int)adjustment.Status, adjustment.Status.ToString(),
            adjustment.IsPosted, adjustment.PostedOn, adjustment.JournalEntryId,
            adjustment.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(
        SaveStockAdjustmentRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var adjustment = new StockAdjustment
        {
            AdjustmentNo = await numbers.NextAsync(Type, request.AdjustmentDate, ct),
            AdjustmentDate = request.AdjustmentDate,
            Direction = (StockAdjustmentDirection)request.Direction,
            AdjustmentReasonId = request.AdjustmentReasonId,
            Remarks = request.Remarks,
            Status = DocumentStatus.Draft
        };

        await BuildLinesAsync(adjustment, request, ct);

        db.StockAdjustments.Add(adjustment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("STOCK_ADJUSTMENT_CREATED", nameof(StockAdjustment),
            adjustment.Id, adjustment.AdjustmentNo, ct: ct);

        return Result<long>.Success(adjustment.Id);
    }

    public async Task<Result> UpdateAsync(
        long id, SaveStockAdjustmentRequest request, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (adjustment is null) return Result.Fail("NOT_FOUND", "Stock adjustment not found.");

        if (adjustment.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A stock adjustment can only be edited while it is Draft or Rejected. This one is {adjustment.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        adjustment.AdjustmentDate = request.AdjustmentDate;
        adjustment.Direction = (StockAdjustmentDirection)request.Direction;
        adjustment.AdjustmentReasonId = request.AdjustmentReasonId;
        adjustment.Remarks = request.Remarks;
        adjustment.Status = DocumentStatus.Draft;

        db.StockAdjustmentLines.RemoveRange(adjustment.Lines);
        adjustment.Lines.Clear();
        await BuildLinesAsync(adjustment, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("STOCK_ADJUSTMENT_UPDATED", nameof(StockAdjustment),
            adjustment.Id, adjustment.AdjustmentNo, ct: ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (adjustment is null) return Result.Fail("NOT_FOUND", "Stock adjustment not found.");

        if (adjustment.Status != DocumentStatus.Draft || adjustment.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft adjustment can be deleted.");
        }

        db.StockAdjustments.Remove(adjustment);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("STOCK_ADJUSTMENT_DELETED", nameof(StockAdjustment),
            id, adjustment.AdjustmentNo, ct: ct);

        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (adjustment is null) return Result.Fail("NOT_FOUND", "Stock adjustment not found.");

        if (adjustment.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected adjustment can be submitted. This one is {adjustment.Status}.");
        }

        if (adjustment.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A stock adjustment must have at least one line.");
        }

        if (adjustment.Direction == StockAdjustmentDirection.Out)
        {
            var availability = await stock.CheckAvailabilityAsync(
                adjustment.Lines.Select(l => (l.ItemId, l.Quantity)).ToList(), ct);
            if (availability.IsFailure) return availability;
        }

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This adjustment cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var initiated = await approvals.InitiateAsync(
            Type, adjustment.Id, adjustment.AdjustmentNo, adjustment.TotalValue, ct);

        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        adjustment.SubmittedOn = clock.UtcNow;
        adjustment.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            adjustment.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        return await PostAsync(adjustment, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (adjustment is null) return Result.Fail("NOT_FOUND", "Stock adjustment not found.");

        if (adjustment.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only an adjustment awaiting approval can be approved. This one is {adjustment.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, adjustment.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value) return Result.Success();

        return await PostAsync(adjustment, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (adjustment is null) return Result.Fail("NOT_FOUND", "Stock adjustment not found.");

        if (adjustment.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an adjustment awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, adjustment.Id, remarks, ct);
        if (result.IsFailure) return result;

        adjustment.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("STOCK_ADJUSTMENT_REJECTED", nameof(StockAdjustment),
            adjustment.Id, adjustment.AdjustmentNo, remarks, ct);

        return Result.Success();
    }

    private async Task<Result> PostAsync(StockAdjustment adjustment, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        var isInbound = adjustment.Direction == StockAdjustmentDirection.In;

        var movements = adjustment.Lines.Select(l => new StockMovementRequest(
            l.ItemId,
            isInbound ? StockMovementType.AdjustmentIn : StockMovementType.AdjustmentOut,
            QuantityIn: isInbound ? l.Quantity : 0,
            QuantityOut: isInbound ? 0 : l.Quantity,
            UnitCost: isInbound ? l.UnitCost : 0,
            SourceLineId: l.Id)).ToList();

        var stockResult = await stock.PostAsync(
            Type, adjustment.Id, adjustment.AdjustmentNo, clock.Now, movements, ct);

        if (stockResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(stockResult.ErrorCode!, stockResult.ErrorMessage!, stockResult.Details);
        }

        // An outbound adjustment is valued by the ledger at the running average, so take those
        // figures back onto the lines before the journal is written.
        if (!isInbound)
        {
            foreach (var applied in stockResult.Value!.Lines)
            {
                var line = adjustment.Lines.FirstOrDefault(l => l.Id == applied.SourceLineId);
                if (line is null) continue;
                line.UnitCost = applied.UnitCost;
                line.LineTotal = applied.TotalCost;
            }

            adjustment.TotalValue = Round(adjustment.Lines.Sum(l => l.LineTotal));
        }

        var value = adjustment.TotalValue;

        var glResult = await gl.PostAsync(new PostingRequest(
            Type, adjustment.Id, adjustment.AdjustmentNo, adjustment.AdjustmentDate,
            $"Stock adjustment {adjustment.AdjustmentNo}",
            isInbound
                ?
                [
                    new PostingLine(GlMappingSlot.InventoryControl, value, 0, "Stock found on count"),
                    new PostingLine(GlMappingSlot.StockAdjustmentGain, 0, value, "Stock found on count")
                ]
                :
                [
                    new PostingLine(GlMappingSlot.StockAdjustmentLoss, value, 0, "Stock short on count"),
                    new PostingLine(GlMappingSlot.InventoryControl, 0, value, "Stock short on count")
                ]), ct);

        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        adjustment.Status = DocumentStatus.Completed;
        adjustment.ApprovedOn = clock.UtcNow;
        adjustment.ApprovedBy = currentUser.UserId;
        adjustment.IsPosted = true;
        adjustment.PostedOn = clock.UtcNow;
        adjustment.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("STOCK_ADJUSTMENT_POSTED", nameof(StockAdjustment),
            adjustment.Id, adjustment.AdjustmentNo, $"{adjustment.Direction} {value:N2}", ct);

        return Result.Success();
    }

    private async Task<Result> ValidateAsync(SaveStockAdjustmentRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");

        if (!Enum.IsDefined((StockAdjustmentDirection)request.Direction))
            errors.Add("The adjustment direction is not recognised.");

        if (request.Direction == (int)StockAdjustmentDirection.In
            && request.Lines.Any(l => l.UnitCost <= 0))
        {
            errors.Add("An inbound adjustment needs a unit cost above zero on every line.");
        }

        if (!await db.AdjustmentReasons.AnyAsync(r => r.Id == request.AdjustmentReasonId && r.IsActive, ct))
            errors.Add("The selected reason does not exist or is inactive.");

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var validItems = await db.Items
            .Where(i => itemIds.Contains(i.Id) && i.IsActive && i.IsStockItem)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in itemIds.Except(validItems))
        {
            errors.Add($"Item {missing} does not exist, is inactive, or is not a stock item.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The stock adjustment could not be saved.", errors);
    }

    private async Task BuildLinesAsync(
        StockAdjustment adjustment, SaveStockAdjustmentRequest request, CancellationToken ct)
    {
        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();

        var balances = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => new { b.QuantityOnHand, b.AverageCost }, ct);

        var isInbound = request.Direction == (int)StockAdjustmentDirection.In;

        var lineNo = 1;
        decimal total = 0;

        foreach (var line in request.Lines)
        {
            var balance = balances.GetValueOrDefault(line.ItemId);

            // Inbound uses the entered cost; outbound is valued at the current average and is
            // corrected again from the ledger at posting time.
            var cost = isInbound ? line.UnitCost : balance?.AverageCost ?? 0;
            var lineTotal = Round(line.Quantity * cost);

            adjustment.Lines.Add(new StockAdjustmentLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                SystemQuantity = balance?.QuantityOnHand ?? 0,
                Quantity = line.Quantity,
                UnitCost = cost,
                LineTotal = lineTotal,
                Remarks = line.Remarks
            });

            total += lineTotal;
        }

        adjustment.TotalValue = Round(total);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
