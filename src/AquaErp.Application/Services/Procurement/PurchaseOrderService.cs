using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Procurement;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Procurement;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Procurement;

public interface IPurchaseOrderService
{
    Task<PagedResult<PurchaseOrderListDto>> GetPagedAsync(PurchaseOrderQuery query, CancellationToken ct = default);
    Task<PurchaseOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SavePurchaseOrderRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SavePurchaseOrderRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
    Task<Result> CloseAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<PendingPoLineDto>> GetPendingLinesAsync(long supplierId, CancellationToken ct = default);
}

/// <summary>
/// Purchase orders, both the ordinary flow and the direct one.
///
/// A direct order is the same document with IsDirect set. It still collects approvals and
/// still produces a GRN, so a same-visit purchase leaves the same trail as a planned one;
/// what it skips is the wait between ordering and receiving, not the controls.
/// </summary>
public sealed class PurchaseOrderService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IPurchaseOrderService
{
    public async Task<PagedResult<PurchaseOrderListDto>> GetPagedAsync(
        PurchaseOrderQuery query, CancellationToken ct = default)
    {
        var source = db.PurchaseOrders.AsNoTracking();

        if (query.IsDirect is { } direct) source = source.Where(p => p.IsDirect == direct);
        if (query.SupplierId is { } supplierId) source = source.Where(p => p.SupplierId == supplierId);
        if (query.Status is { } status) source = source.Where(p => (int)p.Status == status);
        if (query.FromDate is { } from) source = source.Where(p => p.PoDate >= from);
        if (query.ToDate is { } to) source = source.Where(p => p.PoDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(p =>
                p.PoNo.Contains(term) ||
                p.Supplier.SupplierName.Contains(term) ||
                (p.SupplierReferenceNo != null && p.SupplierReferenceNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(p => p.PoDate).ThenByDescending(p => p.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(p => new PurchaseOrderListDto(
                p.Id, p.PoNo, p.PoDate, p.IsDirect, p.SupplierId, p.Supplier.SupplierName,
                p.ExpectedDeliveryDate, p.NetTotal, (int)p.Status, p.Status.ToString(),
                // Guard the divide: an order with no quantity would otherwise blow up the list.
                p.Lines.Sum(l => l.Quantity) == 0
                    ? 0
                    : p.Lines.Sum(l => l.ReceivedQuantity) / p.Lines.Sum(l => l.Quantity) * 100,
                p.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<PurchaseOrderListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<PurchaseOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.PoNo, p.PoDate, p.IsDirect, p.SupplierId,
                SupplierName = p.Supplier.SupplierName,
                p.SupplierReferenceNo, p.ExpectedDeliveryDate, p.PaymentTermId,
                PaymentTermName = p.PaymentTerm != null ? p.PaymentTerm.Name : null,
                p.Remarks, p.SubTotal, p.DiscountAmount, p.TaxAmount, p.OtherCharges, p.NetTotal,
                p.Status, p.SubmittedOn, p.ApprovedOn, p.CancelReason,
                Lines = p.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.Quantity, l.ReceivedQuantity, l.Quantity - l.ReceivedQuantity,
                    l.UnitPrice, l.DiscountPercent, l.DiscountAmount,
                    l.TaxCodeId, l.TaxPercent, l.TaxAmount, l.LineTotal, l.Remarks)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (po is null) return null;

        var type = po.IsDirect ? TransactionTypeCode.DirectPurchaseOrder : TransactionTypeCode.PurchaseOrder;
        var approval = await approvals.GetStatusAsync(type, id, ct);

        return new PurchaseOrderDetailDto(
            po.Id, po.PoNo, po.PoDate, po.IsDirect, po.SupplierId, po.SupplierName,
            po.SupplierReferenceNo, po.ExpectedDeliveryDate, po.PaymentTermId, po.PaymentTermName,
            po.Remarks, po.SubTotal, po.DiscountAmount, po.TaxAmount, po.OtherCharges, po.NetTotal,
            (int)po.Status, po.Status.ToString(), po.SubmittedOn, po.ApprovedOn, po.CancelReason,
            po.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SavePurchaseOrderRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var type = request.IsDirect ? TransactionTypeCode.DirectPurchaseOrder : TransactionTypeCode.PurchaseOrder;

        await using var transaction = await db.BeginTransactionAsync(ct);

        var po = new PurchaseOrder
        {
            PoNo = await numbers.NextAsync(type, request.PoDate, ct),
            PoDate = request.PoDate,
            SupplierId = request.SupplierId,
            IsDirect = request.IsDirect,
            SupplierReferenceNo = request.SupplierReferenceNo,
            ExpectedDeliveryDate = request.ExpectedDeliveryDate,
            PaymentTermId = request.PaymentTermId,
            Remarks = request.Remarks,
            OtherCharges = request.OtherCharges,
            Status = DocumentStatus.Draft
        };

        await BuildLinesAsync(po, request, ct);

        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PO_CREATED", nameof(PurchaseOrder), po.Id, po.PoNo, ct: ct);
        return Result<long>.Success(po.Id);
    }

    public async Task<Result> UpdateAsync(long id, SavePurchaseOrderRequest request, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status != DocumentStatus.Draft && po.Status != DocumentStatus.Rejected)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A purchase order can only be edited while it is Draft or Rejected. This one is {po.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        po.PoDate = request.PoDate;
        po.SupplierId = request.SupplierId;
        po.SupplierReferenceNo = request.SupplierReferenceNo;
        po.ExpectedDeliveryDate = request.ExpectedDeliveryDate;
        po.PaymentTermId = request.PaymentTermId;
        po.Remarks = request.Remarks;
        po.OtherCharges = request.OtherCharges;
        // A rejected document returns to draft when it is corrected.
        po.Status = DocumentStatus.Draft;

        db.PurchaseOrderLines.RemoveRange(po.Lines);
        po.Lines.Clear();
        await BuildLinesAsync(po, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_UPDATED", nameof(PurchaseOrder), po.Id, po.PoNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status != DocumentStatus.Draft)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                "Only a draft purchase order can be deleted. Cancel it instead to keep the trail.");
        }

        db.PurchaseOrders.Remove(po);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_DELETED", nameof(PurchaseOrder), po.Id, po.PoNo, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Moves a draft into its approval chain. When no chain applies at this value the order is
    /// approved immediately, so a plant that does not want approvals simply configures none.
    /// </summary>
    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected purchase order can be submitted. This one is {po.Status}.");
        }

        if (!await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == id, ct))
        {
            return Result.Fail("NO_LINES", "A purchase order must have at least one line before it is submitted.");
        }

        var type = po.TransactionType;
        var initiated = await approvals.InitiateAsync(type, po.Id, po.PoNo, po.NetTotal, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        po.SubmittedOn = clock.UtcNow;
        po.SubmittedBy = currentUser.UserId;
        po.Status = initiated.Value > 0 ? DocumentStatus.PendingApproval : DocumentStatus.Approved;

        if (po.Status == DocumentStatus.Approved)
        {
            po.ApprovedOn = clock.UtcNow;
            po.ApprovedBy = currentUser.UserId;
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_SUBMITTED", nameof(PurchaseOrder), po.Id, po.PoNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a purchase order awaiting approval can be approved. This one is {po.Status}.");
        }

        var result = await approvals.ApproveAsync(po.TransactionType, po.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        // The document only advances once every configured level has signed.
        if (result.Value)
        {
            po.Status = DocumentStatus.Approved;
            po.ApprovedOn = clock.UtcNow;
            po.ApprovedBy = currentUser.UserId;
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_APPROVED", nameof(PurchaseOrder), po.Id, po.PoNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a purchase order awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(po.TransactionType, po.Id, remarks, ct);
        if (result.IsFailure) return result;

        po.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_REJECTED", nameof(PurchaseOrder), po.Id, po.PoNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status is DocumentStatus.Cancelled or DocumentStatus.Closed)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", $"This purchase order is already {po.Status}.");
        }

        // Cancelling would orphan goods already booked in, so the receipts must be dealt with first.
        if (po.Lines.Any(l => l.ReceivedQuantity > 0))
        {
            return Result.Fail("PARTIALLY_RECEIVED",
                "Goods have already been received against this order. Cancel or reverse the GRNs first.");
        }

        await approvals.CancelAsync(po.TransactionType, po.Id, ct);

        po.Status = DocumentStatus.Cancelled;
        po.CancelledOn = clock.UtcNow;
        po.CancelledBy = currentUser.UserId;
        po.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_CANCELLED", nameof(PurchaseOrder), po.Id, po.PoNo, reason, ct);
        return Result.Success();
    }

    /// <summary>Closes an order that was only part delivered and will not be completed.</summary>
    public async Task<Result> CloseAsync(long id, CancellationToken ct = default)
    {
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (po is null) return Result.Fail("NOT_FOUND", "Purchase order not found.");

        if (po.Status is not (DocumentStatus.Approved or DocumentStatus.PartiallyReceived))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                "Only an approved or partly received purchase order can be closed.");
        }

        po.Status = DocumentStatus.Closed;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PO_CLOSED", nameof(PurchaseOrder), po.Id, po.PoNo, ct: ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<PendingPoLineDto>> GetPendingLinesAsync(
        long supplierId, CancellationToken ct = default)
        => await db.PurchaseOrderLines
            .AsNoTracking()
            .Where(l => l.PurchaseOrder.SupplierId == supplierId
                        && !l.PurchaseOrder.IsDirect
                        && (l.PurchaseOrder.Status == DocumentStatus.Approved
                            || l.PurchaseOrder.Status == DocumentStatus.PartiallyReceived)
                        && l.Quantity > l.ReceivedQuantity)
            .OrderBy(l => l.PurchaseOrder.PoDate).ThenBy(l => l.LineNo)
            .Select(l => new PendingPoLineDto(
                l.PurchaseOrderId, l.PurchaseOrder.PoNo, l.PurchaseOrder.PoDate,
                l.Id, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                l.Quantity, l.ReceivedQuantity, l.Quantity - l.ReceivedQuantity,
                l.UnitPrice, l.TaxCodeId, l.TaxPercent))
            .ToListAsync(ct);

    private async Task<Result> ValidateAsync(SavePurchaseOrderRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");
        if (request.Lines.Any(l => l.UnitPrice < 0)) errors.Add("A unit price cannot be negative.");
        if (request.Lines.Any(l => l.DiscountPercent is < 0 or > 100))
            errors.Add("A line discount must be between 0 and 100 percent.");

        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId && s.IsActive, ct))
            errors.Add("The selected supplier does not exist or is inactive.");

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var validItems = await db.Items
            .Where(i => itemIds.Contains(i.Id) && i.IsActive && i.IsPurchasable)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in itemIds.Except(validItems))
        {
            errors.Add($"Item {missing} does not exist, is inactive, or is not marked purchasable.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The purchase order could not be saved.", errors);
    }

    /// <summary>
    /// Builds the lines and rolls the header totals up from them, so the header can never
    /// disagree with what it contains.
    /// </summary>
    private async Task BuildLinesAsync(PurchaseOrder po, SavePurchaseOrderRequest request, CancellationToken ct)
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

            po.Lines.Add(new PurchaseOrderLine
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
                LineTotal = net + tax,
                Remarks = line.Remarks
            });

            subTotal += gross;
            discountTotal += discount;
            taxTotal += tax;
        }

        po.SubTotal = Round(subTotal);
        po.DiscountAmount = Round(discountTotal);
        po.TaxAmount = Round(taxTotal);
        po.NetTotal = Round(subTotal - discountTotal + taxTotal + request.OtherCharges);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
