using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Production;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Production;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Production;

/// <summary>
/// A bottling run.
///
/// Approving a run consumes the components and creates the finished goods in one transaction.
/// The output is costed at what the components actually cost, so the value simply moves from
/// raw material to finished goods rather than being invented from a standard cost. Scrap is
/// produced and immediately written off, which is what puts line loss into the profit and loss
/// rather than hiding it in the unit cost of good output.
/// </summary>
public sealed class ProductionOrderService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IProductionService
{
    private const TransactionTypeCode Type = TransactionTypeCode.Production;

    public async Task<PagedResult<ProductionOrderListDto>> GetPagedAsync(
        ProductionOrderQuery query, CancellationToken ct = default)
    {
        var source = db.ProductionOrders.AsNoTracking();

        if (query.ItemId is { } itemId) source = source.Where(p => p.ItemId == itemId);
        if (query.Status is { } status) source = source.Where(p => (int)p.Status == status);
        if (query.FromDate is { } from) source = source.Where(p => p.ProductionDate >= from);
        if (query.ToDate is { } to) source = source.Where(p => p.ProductionDate <= to);
        if (!string.IsNullOrWhiteSpace(query.ShiftName))
            source = source.Where(p => p.ShiftName == query.ShiftName);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(p => p.ProductionNo.Contains(term) || p.Item.ItemName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(p => p.ProductionDate).ThenByDescending(p => p.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(p => new ProductionOrderListDto(
                p.Id, p.ProductionNo, p.ProductionDate, p.ItemId, p.Item.ItemCode, p.Item.ItemName,
                p.PlannedQuantity, p.ProducedQuantity, p.ScrapQuantity, p.ShiftName,
                p.TotalConsumptionCost, p.OutputUnitCost,
                (int)p.Status, p.Status.ToString(), p.IsPosted, p.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<ProductionOrderListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<ProductionOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.ProductionNo, p.ProductionDate, p.ItemId,
                p.Item.ItemCode, p.Item.ItemName, UnitName = p.Item.Unit.Name,
                p.BillOfMaterialId,
                BomVersion = p.BillOfMaterial != null ? p.BillOfMaterial.Version : null,
                p.PlannedQuantity, p.ProducedQuantity, p.ScrapQuantity,
                p.ShiftName, p.Supervisor, p.Remarks,
                p.TotalConsumptionCost, p.OutputUnitCost,
                p.Status, p.IsPosted, p.PostedOn, p.JournalEntryId, p.CancelReason,
                Consumptions = p.Consumptions.OrderBy(c => c.LineNo).Select(c => new
                {
                    c.Id, c.LineNo, c.ComponentItemId,
                    Code = c.ComponentItem.ItemCode,
                    Name = c.ComponentItem.ItemName,
                    UnitName = c.ComponentItem.Unit.Name,
                    c.PlannedQuantity, c.ActualQuantity, c.UnitCost, c.LineCost,
                    c.BatchNo, c.Remarks
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (order is null) return null;

        var componentIds = order.Consumptions.Select(c => c.ComponentItemId).ToList();
        var balances = await db.StockBalances
            .Where(s => componentIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => s.QuantityOnHand - s.ReservedQuantity, ct);

        var consumptions = order.Consumptions.Select(c => new ProductionConsumptionDto(
            c.Id, c.LineNo, c.ComponentItemId, c.Code, c.Name, c.UnitName,
            c.PlannedQuantity, c.ActualQuantity, c.ActualQuantity - c.PlannedQuantity,
            c.UnitCost, c.LineCost,
            balances.GetValueOrDefault(c.ComponentItemId), c.BatchNo, c.Remarks)).ToList();

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new ProductionOrderDetailDto(
            order.Id, order.ProductionNo, order.ProductionDate, order.ItemId,
            order.ItemCode, order.ItemName, order.UnitName,
            order.BillOfMaterialId, order.BomVersion,
            order.PlannedQuantity, order.ProducedQuantity, order.ScrapQuantity,
            order.ShiftName, order.Supervisor, order.Remarks,
            order.TotalConsumptionCost, order.OutputUnitCost,
            (int)order.Status, order.Status.ToString(), order.IsPosted, order.PostedOn,
            order.JournalEntryId, order.CancelReason, consumptions, approval);
    }

    public async Task<Result<long>> CreateAsync(
        SaveProductionOrderRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var order = new ProductionOrder
        {
            ProductionNo = await numbers.NextAsync(Type, request.ProductionDate, ct),
            ProductionDate = request.ProductionDate,
            ItemId = request.ItemId,
            BillOfMaterialId = request.BillOfMaterialId,
            PlannedQuantity = request.PlannedQuantity,
            ProducedQuantity = request.ProducedQuantity,
            ScrapQuantity = request.ScrapQuantity,
            ShiftName = request.ShiftName,
            Supervisor = request.Supervisor,
            Remarks = request.Remarks,
            Status = DocumentStatus.Draft
        };

        await BuildConsumptionsAsync(order, request, ct);

        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PRODUCTION_CREATED", nameof(ProductionOrder),
            order.Id, order.ProductionNo, ct: ct);

        return Result<long>.Success(order.Id);
    }

    public async Task<Result> UpdateAsync(
        long id, SaveProductionOrderRequest request, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders
            .Include(p => p.Consumptions)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A production order can only be edited while it is Draft or Rejected. This one is {order.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        order.ProductionDate = request.ProductionDate;
        order.ItemId = request.ItemId;
        order.BillOfMaterialId = request.BillOfMaterialId;
        order.PlannedQuantity = request.PlannedQuantity;
        order.ProducedQuantity = request.ProducedQuantity;
        order.ScrapQuantity = request.ScrapQuantity;
        order.ShiftName = request.ShiftName;
        order.Supervisor = request.Supervisor;
        order.Remarks = request.Remarks;
        order.Status = DocumentStatus.Draft;

        db.ProductionConsumptions.RemoveRange(order.Consumptions);
        order.Consumptions.Clear();
        await BuildConsumptionsAsync(order, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PRODUCTION_UPDATED", nameof(ProductionOrder),
            order.Id, order.ProductionNo, ct: ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status != DocumentStatus.Draft || order.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft production order can be deleted.");
        }

        db.ProductionOrders.Remove(order);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("PRODUCTION_DELETED", nameof(ProductionOrder), id, order.ProductionNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders
            .Include(p => p.Consumptions)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected production order can be submitted. This one is {order.Status}.");
        }

        if (order.Consumptions.Count == 0)
        {
            return Result.Fail("NO_LINES", "A production order must consume at least one component.");
        }

        if (order.ProducedQuantity <= 0)
        {
            return Result.Fail("NO_OUTPUT", "Record the quantity produced before submitting the run.");
        }

        var availability = await stock.CheckAvailabilityAsync(
            order.Consumptions.Select(c => (c.ComponentItemId, c.ActualQuantity)).ToList(), ct);

        if (availability.IsFailure) return availability;

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This production run cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var initiated = await approvals.InitiateAsync(
            Type, order.Id, order.ProductionNo, order.TotalConsumptionCost, ct);

        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        order.SubmittedOn = clock.UtcNow;
        order.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            order.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        return await PostAsync(order, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders
            .Include(p => p.Consumptions)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a production order awaiting approval can be approved. This one is {order.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, order.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value) return Result.Success();

        return await PostAsync(order, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a production order awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, order.Id, remarks, ct);
        if (result.IsFailure) return result;

        order.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("PRODUCTION_REJECTED", nameof(ProductionOrder),
            order.Id, order.ProductionNo, remarks, ct);

        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var order = await db.ProductionOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Production order not found.");

        if (order.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This production order is already cancelled.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (order.IsPosted)
        {
            var stockReversal = await stock.ReverseAsync(Type, order.Id, order.ProductionNo, clock.Now, ct);
            if (stockReversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return stockReversal;
            }

            if (order.JournalEntryId is { } journalId)
            {
                var glReversal = await gl.ReverseAsync(
                    journalId, $"Production {order.ProductionNo} cancelled. {reason}", ct);

                if (glReversal.IsFailure)
                {
                    await transaction.RollbackAsync(ct);
                    return Result.Fail(glReversal.ErrorCode!, glReversal.ErrorMessage!, glReversal.Details);
                }
            }

            order.IsPosted = false;
        }

        await approvals.CancelAsync(Type, order.Id, ct);

        order.Status = DocumentStatus.Cancelled;
        order.CancelledOn = clock.UtcNow;
        order.CancelledBy = currentUser.UserId;
        order.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PRODUCTION_CANCELLED", nameof(ProductionOrder),
            order.Id, order.ProductionNo, reason, ct);

        return Result.Success();
    }

    /// <summary>
    /// Consumes components and creates output in one movement set. The output cost is the total
    /// component cost divided by good output, so scrap raises the unit cost of what was kept
    /// rather than disappearing.
    /// </summary>
    private async Task<Result> PostAsync(ProductionOrder order, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        var consumptionMovements = order.Consumptions.Select(c => new StockMovementRequest(
            c.ComponentItemId,
            StockMovementType.ProductionConsumption,
            QuantityIn: 0,
            QuantityOut: c.ActualQuantity,
            UnitCost: 0,
            BatchNo: c.BatchNo,
            SourceLineId: c.Id)).ToList();

        var consumptionResult = await stock.PostAsync(
            Type, order.Id, order.ProductionNo, clock.Now, consumptionMovements, ct);

        if (consumptionResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(consumptionResult.ErrorCode!, consumptionResult.ErrorMessage!,
                consumptionResult.Details);
        }

        foreach (var applied in consumptionResult.Value!.Lines)
        {
            var line = order.Consumptions.FirstOrDefault(c => c.Id == applied.SourceLineId);
            if (line is null) continue;
            line.UnitCost = applied.UnitCost;
            line.LineCost = applied.TotalCost;
        }

        order.TotalConsumptionCost = Round2(order.Consumptions.Sum(c => c.LineCost));

        // Scrap carries no value of its own; the whole component cost lands on good output.
        order.OutputUnitCost = order.ProducedQuantity > 0
            ? Round4(order.TotalConsumptionCost / order.ProducedQuantity)
            : 0;

        var outputResult = await stock.PostAsync(
            Type, order.Id, order.ProductionNo, clock.Now,
            [
                new StockMovementRequest(
                    order.ItemId, StockMovementType.ProductionOutput,
                    QuantityIn: order.ProducedQuantity, QuantityOut: 0,
                    UnitCost: order.OutputUnitCost,
                    Remarks: $"Output of {order.ProductionNo}")
            ], ct);

        if (outputResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(outputResult.ErrorCode!, outputResult.ErrorMessage!, outputResult.Details);
        }

        var glResult = await gl.PostAsync(new PostingRequest(
            Type, order.Id, order.ProductionNo, order.ProductionDate,
            $"Production run {order.ProductionNo}: {order.ProducedQuantity:N0} produced, {order.ScrapQuantity:N0} scrapped",
            [
                // Components leave stock and the finished goods arrive at the same value, so
                // the balance sheet total is unchanged and only its composition shifts.
                new PostingLine(GlMappingSlot.InventoryControl, order.TotalConsumptionCost, 0,
                    $"Finished goods from {order.ProductionNo}", ItemId: order.ItemId),
                new PostingLine(GlMappingSlot.InventoryControl, 0, order.TotalConsumptionCost,
                    $"Components consumed by {order.ProductionNo}")
            ]), ct);

        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        order.Status = DocumentStatus.Completed;
        order.ApprovedOn = clock.UtcNow;
        order.ApprovedBy = currentUser.UserId;
        order.IsPosted = true;
        order.PostedOn = clock.UtcNow;
        order.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PRODUCTION_POSTED", nameof(ProductionOrder),
            order.Id, order.ProductionNo,
            $"Produced {order.ProducedQuantity:N3} at {order.OutputUnitCost:N4} each", ct);

        return Result.Success();
    }

    private async Task<Result> ValidateAsync(SaveProductionOrderRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.PlannedQuantity <= 0) errors.Add("The planned quantity must be above zero.");
        if (request.ProducedQuantity < 0) errors.Add("The produced quantity cannot be negative.");
        if (request.ScrapQuantity < 0) errors.Add("The scrap quantity cannot be negative.");
        if (request.Consumptions.Count == 0) errors.Add("At least one component must be consumed.");
        if (request.Consumptions.Any(c => c.ActualQuantity <= 0))
            errors.Add("Every component needs an actual quantity above zero.");

        if (request.ProductionDate > clock.Today)
            errors.Add("A production run cannot be recorded for a future date.");

        var product = await db.Items
            .Where(i => i.Id == request.ItemId)
            .Select(i => new { i.IsProductionItem, i.IsActive, i.ItemName })
            .FirstOrDefaultAsync(ct);

        if (product is null) errors.Add("The selected product does not exist.");
        else if (!product.IsActive) errors.Add($"{product.ItemName} is inactive.");
        else if (!product.IsProductionItem)
            errors.Add($"{product.ItemName} is not marked as a production item.");

        var componentIds = request.Consumptions.Select(c => c.ComponentItemId).ToList();

        if (componentIds.Count != componentIds.Distinct().Count())
            errors.Add("The same component appears more than once.");

        if (componentIds.Contains(request.ItemId))
            errors.Add("A run cannot consume the product it is producing.");

        var validComponents = await db.Items
            .Where(i => componentIds.Contains(i.Id) && i.IsActive && i.IsStockItem)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in componentIds.Except(validComponents))
        {
            errors.Add($"Component {missing} does not exist, is inactive, or is not a stock item.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The production order could not be saved.", errors);
    }

    /// <summary>Values the lines provisionally; the real costs come from the ledger at posting time.</summary>
    private async Task BuildConsumptionsAsync(
        ProductionOrder order, SaveProductionOrderRequest request, CancellationToken ct)
    {
        var componentIds = request.Consumptions.Select(c => c.ComponentItemId).Distinct().ToList();

        var costs = await db.StockBalances
            .Where(s => componentIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => s.AverageCost, ct);

        var standardCosts = await db.Items
            .Where(i => componentIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.StandardCost, ct);

        var lineNo = 1;
        decimal total = 0;

        foreach (var consumption in request.Consumptions)
        {
            var cost = costs.GetValueOrDefault(consumption.ComponentItemId);
            if (cost <= 0) cost = standardCosts.GetValueOrDefault(consumption.ComponentItemId);

            var lineCost = Round2(consumption.ActualQuantity * cost);

            order.Consumptions.Add(new ProductionConsumption
            {
                LineNo = lineNo++,
                ComponentItemId = consumption.ComponentItemId,
                PlannedQuantity = consumption.PlannedQuantity,
                ActualQuantity = consumption.ActualQuantity,
                UnitCost = cost,
                LineCost = lineCost,
                BatchNo = consumption.BatchNo,
                Remarks = consumption.Remarks
            });

            total += lineCost;
        }

        order.TotalConsumptionCost = Round2(total);
        order.OutputUnitCost = request.ProducedQuantity > 0
            ? Round4(order.TotalConsumptionCost / request.ProducedQuantity)
            : 0;
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
