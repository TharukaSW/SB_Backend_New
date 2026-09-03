using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Sales;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Sales;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Sales;

public interface ISalesOrderService
{
    Task<PagedResult<SalesOrderListDto>> GetPagedAsync(SalesOrderQuery query, CancellationToken ct = default);
    Task<SalesOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveSalesOrderRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveSalesOrderRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
    Task<IReadOnlyList<PendingOrderLineDto>> GetPendingLinesAsync(long customerId, CancellationToken ct = default);
}

/// <summary>
/// Customer orders for finished goods.
///
/// Approving an order reserves the stock rather than moving it. The move happens on dispatch,
/// which is what stops two orders from promising the same bottles and what keeps the ledger
/// tied to physical delivery rather than to a promise.
/// </summary>
public sealed class SalesOrderService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : ISalesOrderService
{
    private const TransactionTypeCode Type = TransactionTypeCode.SalesOrder;

    public async Task<PagedResult<SalesOrderListDto>> GetPagedAsync(
        SalesOrderQuery query, CancellationToken ct = default)
    {
        var source = db.SalesOrders.AsNoTracking();

        if (query.CustomerId is { } customerId) source = source.Where(o => o.CustomerId == customerId);
        if (query.Status is { } status) source = source.Where(o => (int)o.Status == status);
        if (query.FromDate is { } from) source = source.Where(o => o.OrderDate >= from);
        if (query.ToDate is { } to) source = source.Where(o => o.OrderDate <= to);

        if (!string.IsNullOrWhiteSpace(query.RouteName))
        {
            source = source.Where(o => o.Customer.RouteName == query.RouteName);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(o => o.OrderNo.Contains(term) || o.Customer.CustomerName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(o => new SalesOrderListDto(
                o.Id, o.OrderNo, o.OrderDate, o.CustomerId, o.Customer.CustomerName,
                o.Customer.RouteName, o.RequiredDate, o.NetTotal,
                (int)o.Status, o.Status.ToString(),
                o.Lines.Sum(l => l.Quantity) == 0
                    ? 0
                    : o.Lines.Sum(l => l.DispatchedQuantity) / o.Lines.Sum(l => l.Quantity) * 100,
                o.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<SalesOrderListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<SalesOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var order = await db.SalesOrders
            .AsNoTracking()
            .Where(o => o.Id == id)
            .Select(o => new
            {
                o.Id, o.OrderNo, o.OrderDate, o.CustomerId,
                CustomerName = o.Customer.CustomerName,
                o.RequiredDate, o.CustomerReferenceNo, o.Remarks,
                o.SubTotal, o.DiscountAmount, o.TaxAmount, o.NetTotal,
                o.ContainersReceived, o.ContainersIssued, o.ContainerDeposit,
                o.Status, o.CancelReason,
                Lines = o.Lines.OrderBy(l => l.LineNo).Select(l => new SalesOrderLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.Quantity, l.DispatchedQuantity, l.Quantity - l.DispatchedQuantity,
                    l.UnitPrice, l.DiscountPercent, l.DiscountAmount,
                    l.TaxCodeId, l.TaxPercent, l.TaxAmount, l.LineTotal,
                    db.StockBalances.Where(b => b.ItemId == l.ItemId)
                        .Select(b => b.QuantityOnHand - b.ReservedQuantity).FirstOrDefault())).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (order is null) return null;

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new SalesOrderDetailDto(
            order.Id, order.OrderNo, order.OrderDate, order.CustomerId, order.CustomerName,
            order.RequiredDate, order.CustomerReferenceNo, order.Remarks,
            order.SubTotal, order.DiscountAmount, order.TaxAmount, order.NetTotal,
            order.ContainersReceived, order.ContainersIssued, order.ContainerDeposit,
            (int)order.Status, order.Status.ToString(), order.CancelReason, order.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SaveSalesOrderRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var order = new SalesOrder
        {
            OrderNo = await numbers.NextAsync(Type, request.OrderDate, ct),
            OrderDate = request.OrderDate,
            CustomerId = request.CustomerId,
            RequiredDate = request.RequiredDate,
            CustomerReferenceNo = request.CustomerReferenceNo,
            Remarks = request.Remarks,
            ContainersReceived = request.ContainersReceived,
            ContainersIssued = request.ContainersIssued,
            ContainerDeposit = request.ContainerDeposit,
            Status = DocumentStatus.Draft
        };

        await BuildLinesAsync(order, request, ct);

        db.SalesOrders.Add(order);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALES_ORDER_CREATED", nameof(SalesOrder), order.Id, order.OrderNo, ct: ct);
        return Result<long>.Success(order.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveSalesOrderRequest request, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A sales order can only be edited while it is Draft or Rejected. This one is {order.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        order.OrderDate = request.OrderDate;
        order.CustomerId = request.CustomerId;
        order.RequiredDate = request.RequiredDate;
        order.CustomerReferenceNo = request.CustomerReferenceNo;
        order.Remarks = request.Remarks;
        order.ContainersReceived = request.ContainersReceived;
        order.ContainersIssued = request.ContainersIssued;
        order.ContainerDeposit = request.ContainerDeposit;
        order.Status = DocumentStatus.Draft;

        db.SalesOrderLines.RemoveRange(order.Lines);
        order.Lines.Clear();
        await BuildLinesAsync(order, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALES_ORDER_UPDATED", nameof(SalesOrder), order.Id, order.OrderNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status != DocumentStatus.Draft)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a draft sales order can be deleted.");
        }

        db.SalesOrders.Remove(order);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALES_ORDER_DELETED", nameof(SalesOrder), id, order.OrderNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected sales order can be submitted. This one is {order.Status}.");
        }

        if (order.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A sales order must have at least one line.");
        }

        var initiated = await approvals.InitiateAsync(Type, order.Id, order.OrderNo, order.NetTotal, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        order.SubmittedOn = clock.UtcNow;
        order.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            order.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        return await ApproveInternalAsync(order, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a sales order awaiting approval can be approved. This one is {order.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, order.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value) return Result.Success();

        return await ApproveInternalAsync(order, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a sales order awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, order.Id, remarks, ct);
        if (result.IsFailure) return result;

        order.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALES_ORDER_REJECTED", nameof(SalesOrder), order.Id, order.OrderNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var order = await db.SalesOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return Result.Fail("NOT_FOUND", "Sales order not found.");

        if (order.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This sales order is already cancelled.");
        }

        if (order.Lines.Any(l => l.DispatchedQuantity > 0))
        {
            return Result.Fail("PARTIALLY_DISPATCHED",
                "Goods have already been dispatched against this order. Cancel the dispatches first.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        // Give back whatever the approval reserved, so the stock is free for other orders.
        if (order.Status is DocumentStatus.Approved or DocumentStatus.PartiallyReceived)
        {
            await AdjustReservationsAsync(order, release: true, ct);
        }

        await approvals.CancelAsync(Type, order.Id, ct);

        order.Status = DocumentStatus.Cancelled;
        order.CancelledOn = clock.UtcNow;
        order.CancelledBy = currentUser.UserId;
        order.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALES_ORDER_CANCELLED", nameof(SalesOrder), order.Id, order.OrderNo, reason, ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<PendingOrderLineDto>> GetPendingLinesAsync(
        long customerId, CancellationToken ct = default)
        => await db.SalesOrderLines
            .AsNoTracking()
            .Where(l => l.SalesOrder.CustomerId == customerId
                        && (l.SalesOrder.Status == DocumentStatus.Approved
                            || l.SalesOrder.Status == DocumentStatus.PartiallyReceived)
                        && l.Quantity > l.DispatchedQuantity)
            .OrderBy(l => l.SalesOrder.OrderDate).ThenBy(l => l.LineNo)
            .Select(l => new PendingOrderLineDto(
                l.SalesOrderId, l.SalesOrder.OrderNo, l.SalesOrder.OrderDate,
                l.Id, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                l.Quantity, l.DispatchedQuantity, l.Quantity - l.DispatchedQuantity, l.UnitPrice,
                db.StockBalances.Where(b => b.ItemId == l.ItemId)
                    .Select(b => b.QuantityOnHand - b.ReservedQuantity).FirstOrDefault()))
            .ToListAsync(ct);

    /// <summary>
    /// Approval reserves the stock. It is a soft hold, not a movement, so the ledger stays a
    /// record of physical fact while the availability figure reflects what is already promised.
    /// </summary>
    private async Task<Result> ApproveInternalAsync(SalesOrder order, CancellationToken ct)
    {
        var availability = await stock.CheckAvailabilityAsync(
            order.Lines.Select(l => (l.ItemId, l.Quantity)).ToList(), ct);

        if (availability.IsFailure) return availability;

        await using var transaction = await db.BeginTransactionAsync(ct);

        await AdjustReservationsAsync(order, release: false, ct);

        order.Status = DocumentStatus.Approved;
        order.ApprovedOn = clock.UtcNow;
        order.ApprovedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALES_ORDER_APPROVED", nameof(SalesOrder), order.Id, order.OrderNo,
            $"Reserved stock for {order.Lines.Count} lines", ct);

        return Result.Success();
    }

    private async Task AdjustReservationsAsync(SalesOrder order, bool release, CancellationToken ct)
    {
        var itemIds = order.Lines.Select(l => l.ItemId).Distinct().ToList();

        var balances = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, ct);

        foreach (var line in order.Lines)
        {
            if (!balances.TryGetValue(line.ItemId, out var balance)) continue;

            // Only the undelivered part is held; anything already dispatched has left for real.
            var outstanding = line.Quantity - line.DispatchedQuantity;

            balance.ReservedQuantity = release
                ? Math.Max(0, balance.ReservedQuantity - outstanding)
                : balance.ReservedQuantity + outstanding;
        }
    }

    private async Task<Result> ValidateAsync(SaveSalesOrderRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");
        if (request.Lines.Any(l => l.UnitPrice < 0)) errors.Add("A unit price cannot be negative.");
        if (request.Lines.Any(l => l.DiscountPercent is < 0 or > 100))
            errors.Add("A line discount must be between 0 and 100 percent.");

        var customer = await db.Customers
            .Where(c => c.Id == request.CustomerId && c.IsActive)
            .Select(c => new { c.CreditLimit, c.CustomerName })
            .FirstOrDefaultAsync(ct);

        if (customer is null)
        {
            errors.Add("The selected customer does not exist or is inactive.");
        }

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var sellable = await db.Items
            .Where(i => itemIds.Contains(i.Id) && i.IsActive && i.IsSellable)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in itemIds.Except(sellable))
        {
            errors.Add($"Item {missing} does not exist, is inactive, or is not marked sellable.");
        }

        // A credit limit is only meaningful when it has been set to something above zero.
        if (customer is { CreditLimit: > 0 })
        {
            var outstanding = await db.Invoices
                .Where(i => i.InvoiceType == InvoiceType.Sales
                            && i.PartyType == PartyType.Customer
                            && i.PartyId == request.CustomerId
                            && i.Status != DocumentStatus.Cancelled)
                .SumAsync(i => i.NetTotal - i.PaidAmount, ct);

            var orderValue = request.Lines.Sum(l =>
                l.Quantity * l.UnitPrice * (1 - l.DiscountPercent / 100m));

            if (outstanding + orderValue > customer.CreditLimit)
            {
                errors.Add(
                    $"{customer.CustomerName} would exceed their credit limit of {customer.CreditLimit:N2}. " +
                    $"Outstanding {outstanding:N2} plus this order {orderValue:N2}.");
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The sales order could not be saved.", errors);
    }

    private async Task BuildLinesAsync(SalesOrder order, SaveSalesOrderRequest request, CancellationToken ct)
    {
        var taxCodeIds = request.Lines.Where(l => l.TaxCodeId is not null)
            .Select(l => l.TaxCodeId!.Value).Distinct().ToList();

        var taxRates = await db.TaxCodes
            .Where(t => taxCodeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Rate, ct);

        var lineNo = 1;
        decimal subTotal = 0, discountTotal = 0, taxTotal = 0;

        foreach (var line in request.Lines)
        {
            var gross = Round(line.Quantity * line.UnitPrice);
            var discount = Round(gross * line.DiscountPercent / 100m);
            var net = gross - discount;

            var taxRate = line.TaxCodeId is { } id && taxRates.TryGetValue(id, out var rate) ? rate : 0;
            var tax = Round(net * taxRate / 100m);

            order.Lines.Add(new SalesOrderLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                DiscountPercent = line.DiscountPercent,
                DiscountAmount = discount,
                TaxCodeId = line.TaxCodeId,
                TaxPercent = taxRate,
                TaxAmount = tax,
                LineTotal = net + tax
            });

            subTotal += gross;
            discountTotal += discount;
            taxTotal += tax;
        }

        order.SubTotal = Round(subTotal);
        order.DiscountAmount = Round(discountTotal);
        order.TaxAmount = Round(taxTotal);
        order.NetTotal = Round(subTotal - discountTotal + taxTotal + request.ContainerDeposit);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
