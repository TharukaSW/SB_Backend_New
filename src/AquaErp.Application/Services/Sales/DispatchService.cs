using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Sales;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Sales;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Sales;

public interface IDispatchService
{
    Task<PagedResult<DispatchListDto>> GetPagedAsync(DispatchQuery query, CancellationToken ct = default);
    Task<DispatchDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveDispatchRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveDispatchRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
}

/// <summary>
/// Physical delivery against a sales order.
///
/// This is the document that recognises revenue and cost of sale together. The cost is whatever
/// the stock ledger charges out at the moment of dispatch, and it is frozen onto the line, so
/// the margin on a delivery never shifts afterwards when the average cost moves.
/// </summary>
public sealed class DispatchService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IDispatchService
{
    private const TransactionTypeCode Type = TransactionTypeCode.Dispatch;

    public async Task<PagedResult<DispatchListDto>> GetPagedAsync(
        DispatchQuery query, CancellationToken ct = default)
    {
        var source = db.Dispatches.AsNoTracking();

        if (query.CustomerId is { } customerId) source = source.Where(d => d.CustomerId == customerId);
        if (query.SalesOrderId is { } orderId) source = source.Where(d => d.SalesOrderId == orderId);
        if (query.Status is { } status) source = source.Where(d => (int)d.Status == status);
        if (query.FromDate is { } from) source = source.Where(d => d.DispatchDate >= from);
        if (query.ToDate is { } to) source = source.Where(d => d.DispatchDate <= to);
        if (!string.IsNullOrWhiteSpace(query.RouteName))
            source = source.Where(d => d.RouteName == query.RouteName);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(d =>
                d.DispatchNo.Contains(term) ||
                d.Customer.CustomerName.Contains(term) ||
                (d.VehicleNo != null && d.VehicleNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(d => d.DispatchDate).ThenByDescending(d => d.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(d => new DispatchListDto(
                d.Id, d.DispatchNo, d.DispatchDate, d.SalesOrderId, d.SalesOrder.OrderNo,
                d.CustomerId, d.Customer.CustomerName, d.VehicleNo, d.RouteName,
                d.TotalValue, (int)d.Status, d.Status.ToString(), d.IsPosted, d.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<DispatchListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<DispatchDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches
            .AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new
            {
                d.Id, d.DispatchNo, d.DispatchDate, d.SalesOrderId,
                OrderNo = d.SalesOrder.OrderNo,
                d.CustomerId, CustomerName = d.Customer.CustomerName,
                d.VehicleNo, d.DriverName, d.RouteName, d.Remarks,
                d.TotalValue, d.TotalCost, d.ContainersIssued, d.ContainersReturned,
                d.Status, d.IsPosted, d.PostedOn, d.JournalEntryId, d.CancelReason,
                Lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new DispatchLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.SalesOrderLineId, l.Quantity, l.UnitPrice, l.LineTotal,
                    l.UnitCost, l.LineCost, l.BatchNo)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (dispatch is null) return null;

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new DispatchDetailDto(
            dispatch.Id, dispatch.DispatchNo, dispatch.DispatchDate, dispatch.SalesOrderId,
            dispatch.OrderNo, dispatch.CustomerId, dispatch.CustomerName,
            dispatch.VehicleNo, dispatch.DriverName, dispatch.RouteName, dispatch.Remarks,
            dispatch.TotalValue, dispatch.TotalCost, dispatch.ContainersIssued, dispatch.ContainersReturned,
            (int)dispatch.Status, dispatch.Status.ToString(), dispatch.IsPosted, dispatch.PostedOn,
            dispatch.JournalEntryId, dispatch.CancelReason, dispatch.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SaveDispatchRequest request, CancellationToken ct = default)
    {
        var order = await db.SalesOrders
            .Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Id == request.SalesOrderId, ct);

        if (order is null) return Result<long>.Fail("NOT_FOUND", "The sales order was not found.");

        var validation = ValidateAgainstOrder(request, order, null);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var dispatch = new Dispatch
        {
            DispatchNo = await numbers.NextAsync(Type, request.DispatchDate, ct),
            DispatchDate = request.DispatchDate,
            SalesOrderId = order.Id,
            CustomerId = order.CustomerId,
            VehicleNo = request.VehicleNo,
            DriverName = request.DriverName,
            // Default the route from the customer master so the delivery list groups correctly.
            RouteName = request.RouteName ?? await db.Customers
                .Where(c => c.Id == order.CustomerId).Select(c => c.RouteName).FirstOrDefaultAsync(ct),
            Remarks = request.Remarks,
            ContainersIssued = request.ContainersIssued,
            ContainersReturned = request.ContainersReturned,
            Status = DocumentStatus.Draft
        };

        BuildLines(dispatch, request);

        db.Dispatches.Add(dispatch);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DISPATCH_CREATED", nameof(Dispatch), dispatch.Id, dispatch.DispatchNo, ct: ct);
        return Result<long>.Success(dispatch.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveDispatchRequest request, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A dispatch can only be edited while it is Draft or Rejected. This one is {dispatch.Status}.");
        }

        var order = await db.SalesOrders
            .Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Id == dispatch.SalesOrderId, ct);

        if (order is null) return Result.Fail("NOT_FOUND", "The sales order was not found.");

        var validation = ValidateAgainstOrder(request, order, dispatch);
        if (validation.IsFailure) return validation;

        dispatch.DispatchDate = request.DispatchDate;
        dispatch.VehicleNo = request.VehicleNo;
        dispatch.DriverName = request.DriverName;
        dispatch.RouteName = request.RouteName ?? dispatch.RouteName;
        dispatch.Remarks = request.Remarks;
        dispatch.ContainersIssued = request.ContainersIssued;
        dispatch.ContainersReturned = request.ContainersReturned;
        dispatch.Status = DocumentStatus.Draft;

        db.DispatchLines.RemoveRange(dispatch.Lines);
        dispatch.Lines.Clear();
        BuildLines(dispatch, request);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DISPATCH_UPDATED", nameof(Dispatch), dispatch.Id, dispatch.DispatchNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status != DocumentStatus.Draft || dispatch.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft dispatch can be deleted.");
        }

        db.Dispatches.Remove(dispatch);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DISPATCH_DELETED", nameof(Dispatch), id, dispatch.DispatchNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected dispatch can be submitted. This one is {dispatch.Status}.");
        }

        if (dispatch.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A dispatch must have at least one line.");
        }

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This dispatch cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var initiated = await approvals.InitiateAsync(
            Type, dispatch.Id, dispatch.DispatchNo, dispatch.TotalValue, ct);

        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        dispatch.SubmittedOn = clock.UtcNow;
        dispatch.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            dispatch.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        return await PostAsync(dispatch, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a dispatch awaiting approval can be approved. This one is {dispatch.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, dispatch.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value) return Result.Success();

        return await PostAsync(dispatch, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a dispatch awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, dispatch.Id, remarks, ct);
        if (result.IsFailure) return result;

        dispatch.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DISPATCH_REJECTED", nameof(Dispatch), dispatch.Id, dispatch.DispatchNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispatch is null) return Result.Fail("NOT_FOUND", "Dispatch not found.");

        if (dispatch.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This dispatch is already cancelled.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (dispatch.IsPosted)
        {
            var stockReversal = await stock.ReverseAsync(Type, dispatch.Id, dispatch.DispatchNo, clock.Now, ct);
            if (stockReversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return stockReversal;
            }

            if (dispatch.JournalEntryId is { } journalId)
            {
                var glReversal = await gl.ReverseAsync(
                    journalId, $"Dispatch {dispatch.DispatchNo} cancelled. {reason}", ct);

                if (glReversal.IsFailure)
                {
                    await transaction.RollbackAsync(ct);
                    return Result.Fail(glReversal.ErrorCode!, glReversal.ErrorMessage!, glReversal.Details);
                }
            }

            await AdjustOrderQuantitiesAsync(dispatch, reverse: true, ct);
            await AdjustContainerBalanceAsync(dispatch, reverse: true, ct);
            dispatch.IsPosted = false;
        }

        await approvals.CancelAsync(Type, dispatch.Id, ct);

        dispatch.Status = DocumentStatus.Cancelled;
        dispatch.CancelledOn = clock.UtcNow;
        dispatch.CancelledBy = currentUser.UserId;
        dispatch.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DISPATCH_CANCELLED", nameof(Dispatch), dispatch.Id, dispatch.DispatchNo, reason, ct);
        return Result.Success();
    }

    private async Task<Result> PostAsync(Dispatch dispatch, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        var movements = dispatch.Lines.Select(l => new StockMovementRequest(
            l.ItemId,
            StockMovementType.SalesDispatch,
            QuantityIn: 0,
            QuantityOut: l.Quantity,
            // Zero lets the ledger charge out at the running average.
            UnitCost: 0,
            BatchNo: l.BatchNo,
            SourceLineId: l.Id)).ToList();

        var stockResult = await stock.PostAsync(
            Type, dispatch.Id, dispatch.DispatchNo, clock.Now, movements, ct);

        if (stockResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(stockResult.ErrorCode!, stockResult.ErrorMessage!, stockResult.Details);
        }

        // Freeze the cost the ledger actually applied, so the margin on this delivery is fixed.
        foreach (var applied in stockResult.Value!.Lines)
        {
            var line = dispatch.Lines.FirstOrDefault(l => l.Id == applied.SourceLineId);
            if (line is null) continue;
            line.UnitCost = applied.UnitCost;
            line.LineCost = applied.TotalCost;
        }

        dispatch.TotalCost = Round(dispatch.Lines.Sum(l => l.LineCost));

        var glResult = await gl.PostAsync(BuildPosting(dispatch), ct);
        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        await AdjustOrderQuantitiesAsync(dispatch, reverse: false, ct);
        await AdjustContainerBalanceAsync(dispatch, reverse: false, ct);

        dispatch.Status = DocumentStatus.Completed;
        dispatch.ApprovedOn = clock.UtcNow;
        dispatch.ApprovedBy = currentUser.UserId;
        dispatch.IsPosted = true;
        dispatch.PostedOn = clock.UtcNow;
        dispatch.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DISPATCH_POSTED", nameof(Dispatch), dispatch.Id, dispatch.DispatchNo,
            $"Value {dispatch.TotalValue:N2}, cost {dispatch.TotalCost:N2}", ct);

        return Result.Success();
    }

    /// <summary>
    /// Two pairs at once: the customer owes the sale value, and stock becomes cost of sale.
    /// Recognising both here is what makes the profit and loss show a real margin.
    /// </summary>
    private static PostingRequest BuildPosting(Dispatch dispatch)
    {
        var lines = new List<PostingLine>
        {
            new(GlMappingSlot.AccountsReceivable, dispatch.TotalValue, 0,
                $"Dispatch {dispatch.DispatchNo}",
                PartyType: PartyType.Customer, PartyId: dispatch.CustomerId),
            new(GlMappingSlot.SalesRevenue, 0, dispatch.TotalValue, $"Dispatch {dispatch.DispatchNo}")
        };

        if (dispatch.TotalCost > 0)
        {
            lines.Add(new PostingLine(GlMappingSlot.CostOfGoodsSold, dispatch.TotalCost, 0,
                $"Cost of goods on {dispatch.DispatchNo}"));
            lines.Add(new PostingLine(GlMappingSlot.InventoryControl, 0, dispatch.TotalCost,
                $"Cost of goods on {dispatch.DispatchNo}"));
        }

        return new PostingRequest(
            Type, dispatch.Id, dispatch.DispatchNo, dispatch.DispatchDate,
            $"Goods dispatched to customer on {dispatch.DispatchNo}", lines);
    }

    /// <summary>
    /// Rolls delivered quantity onto the order and releases the matching reservation, since the
    /// stock has now physically left rather than merely being promised.
    /// </summary>
    private async Task AdjustOrderQuantitiesAsync(Dispatch dispatch, bool reverse, CancellationToken ct)
    {
        var order = await db.SalesOrders
            .Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Id == dispatch.SalesOrderId, ct);

        if (order is null) return;

        var itemIds = dispatch.Lines.Select(l => l.ItemId).Distinct().ToList();
        var balances = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, ct);

        foreach (var line in dispatch.Lines)
        {
            var orderLine = order.Lines.FirstOrDefault(l => l.Id == line.SalesOrderLineId);
            if (orderLine is not null)
            {
                orderLine.DispatchedQuantity = reverse
                    ? Math.Max(0, orderLine.DispatchedQuantity - line.Quantity)
                    : orderLine.DispatchedQuantity + line.Quantity;
            }

            if (balances.TryGetValue(line.ItemId, out var balance))
            {
                balance.ReservedQuantity = reverse
                    ? balance.ReservedQuantity + line.Quantity
                    : Math.Max(0, balance.ReservedQuantity - line.Quantity);
            }
        }

        order.Status = order.Lines.All(l => l.DispatchedQuantity >= l.Quantity)
            ? DocumentStatus.Completed
            : order.Lines.Any(l => l.DispatchedQuantity > 0)
                ? DocumentStatus.PartiallyReceived
                : DocumentStatus.Approved;
    }

    /// <summary>Tracks returnable containers held by the customer.</summary>
    private async Task AdjustContainerBalanceAsync(Dispatch dispatch, bool reverse, CancellationToken ct)
    {
        if (dispatch.ContainersIssued == 0 && dispatch.ContainersReturned == 0) return;

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == dispatch.CustomerId, ct);
        if (customer is null) return;

        var net = dispatch.ContainersIssued - dispatch.ContainersReturned;
        customer.ContainerBalance += reverse ? -net : net;
    }

    /// <summary>Blocks over-delivery, allowing for what this same dispatch already contributed.</summary>
    private static Result ValidateAgainstOrder(
        SaveDispatchRequest request, SalesOrder order, Dispatch? existing)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");

        if (order.Status is not (DocumentStatus.Approved or DocumentStatus.PartiallyReceived))
        {
            errors.Add($"Goods cannot be dispatched against an order that is {order.Status}.");
        }

        foreach (var line in request.Lines.Where(l => l.SalesOrderLineId is not null))
        {
            var orderLine = order.Lines.FirstOrDefault(l => l.Id == line.SalesOrderLineId);
            if (orderLine is null)
            {
                errors.Add($"Sales order line {line.SalesOrderLineId} does not exist on this order.");
                continue;
            }

            var alreadyOnThisDispatch = existing?.Lines
                .Where(l => l.SalesOrderLineId == line.SalesOrderLineId)
                .Sum(l => l.Quantity) ?? 0;

            var outstanding = orderLine.Quantity - orderLine.DispatchedQuantity + alreadyOnThisDispatch;

            if (line.Quantity > outstanding)
            {
                errors.Add(
                    $"Dispatching {line.Quantity:N3} exceeds the outstanding {outstanding:N3} on the order line.");
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The dispatch could not be saved.", errors);
    }

    private static void BuildLines(Dispatch dispatch, SaveDispatchRequest request)
    {
        var lineNo = 1;
        decimal totalValue = 0;

        foreach (var line in request.Lines)
        {
            var lineTotal = Round(line.Quantity * line.UnitPrice);

            dispatch.Lines.Add(new DispatchLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                SalesOrderLineId = line.SalesOrderLineId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineTotal = lineTotal,
                BatchNo = line.BatchNo
            });

            totalValue += lineTotal;
        }

        dispatch.TotalValue = Round(totalValue);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
