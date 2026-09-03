using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Procurement;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Procurement;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Procurement;

public interface IGrnService
{
    Task<PagedResult<GrnListDto>> GetPagedAsync(GrnQuery query, CancellationToken ct = default);
    Task<GrnDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveGrnRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveGrnRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
    Task<IReadOnlyList<ReturnableGrnLineDto>> GetReturnableLinesAsync(long supplierId, CancellationToken ct = default);
    /// <summary>Callable from the entry screen before the user commits, so a mapping gap is caught early.</summary>
    Task<GlMappingCheckResult> CheckGlMappingAsync(bool isDirect, CancellationToken ct = default);
}

/// <summary>
/// Goods received notes, both against a purchase order and direct.
///
/// Approving a GRN is what moves stock and posts to the ledger, and it does both inside one
/// transaction. Before any of that it re-checks the GL mapping, so the failure the legacy
/// system produced at save time - after building the whole transaction and rolling it back,
/// reporting only an untyped string - is caught here with the exact slot named.
/// </summary>
public sealed class GrnService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IGrnService
{
    public Task<GlMappingCheckResult> CheckGlMappingAsync(bool isDirect, CancellationToken ct = default)
        => gl.CheckMappingAsync(isDirect ? TransactionTypeCode.DirectGrn : TransactionTypeCode.Grn, ct);

    public async Task<PagedResult<GrnListDto>> GetPagedAsync(GrnQuery query, CancellationToken ct = default)
    {
        var source = db.Grns.AsNoTracking();

        if (query.IsDirect is { } direct) source = source.Where(g => g.IsDirect == direct);
        if (query.SupplierId is { } supplierId) source = source.Where(g => g.SupplierId == supplierId);
        if (query.PurchaseOrderId is { } poId) source = source.Where(g => g.PurchaseOrderId == poId);
        if (query.Status is { } status) source = source.Where(g => (int)g.Status == status);
        if (query.FromDate is { } from) source = source.Where(g => g.GrnDate >= from);
        if (query.ToDate is { } to) source = source.Where(g => g.GrnDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(g =>
                g.GrnNo.Contains(term) ||
                g.Supplier.SupplierName.Contains(term) ||
                (g.SupplierInvoiceNo != null && g.SupplierInvoiceNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(g => g.GrnDate).ThenByDescending(g => g.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(g => new GrnListDto(
                g.Id, g.GrnNo, g.GrnDate, g.IsDirect, g.SupplierId, g.Supplier.SupplierName,
                g.PurchaseOrderId, g.PurchaseOrder != null ? g.PurchaseOrder.PoNo : null,
                g.SupplierInvoiceNo, g.NetTotal, (int)g.Status, g.Status.ToString(), g.IsPosted, g.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<GrnListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<GrnDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var grn = await db.Grns
            .AsNoTracking()
            .Where(g => g.Id == id)
            .Select(g => new
            {
                g.Id, g.GrnNo, g.GrnDate, g.IsDirect, g.SupplierId,
                SupplierName = g.Supplier.SupplierName,
                g.PurchaseOrderId,
                PoNo = g.PurchaseOrder != null ? g.PurchaseOrder.PoNo : null,
                g.SupplierInvoiceNo, g.SupplierInvoiceDate, g.DeliveryNoteNo, g.VehicleNo, g.Remarks,
                g.SubTotal, g.DiscountAmount, g.TaxAmount, g.OtherCharges, g.NetTotal,
                g.Status, g.IsPosted, g.PostedOn, g.JournalEntryId, g.CancelReason,
                Lines = g.Lines.OrderBy(l => l.LineNo).Select(l => new GrnLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.PurchaseOrderLineId, l.OrderedQuantity, l.ReceivedQuantity, l.FreeQuantity,
                    l.ReturnedQuantity, l.ReceivedQuantity + l.FreeQuantity - l.ReturnedQuantity,
                    l.UnitCost, l.DiscountPercent, l.DiscountAmount,
                    l.TaxCodeId, l.TaxPercent, l.TaxAmount, l.LineTotal,
                    l.BatchNo, l.ExpiryDate, l.Remarks)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (grn is null) return null;

        var type = grn.IsDirect ? TransactionTypeCode.DirectGrn : TransactionTypeCode.Grn;
        var approval = await approvals.GetStatusAsync(type, id, ct);

        return new GrnDetailDto(
            grn.Id, grn.GrnNo, grn.GrnDate, grn.IsDirect, grn.SupplierId, grn.SupplierName,
            grn.PurchaseOrderId, grn.PoNo, grn.SupplierInvoiceNo, grn.SupplierInvoiceDate,
            grn.DeliveryNoteNo, grn.VehicleNo, grn.Remarks,
            grn.SubTotal, grn.DiscountAmount, grn.TaxAmount, grn.OtherCharges, grn.NetTotal,
            (int)grn.Status, grn.Status.ToString(), grn.IsPosted, grn.PostedOn, grn.JournalEntryId,
            grn.CancelReason, grn.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SaveGrnRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var isDirect = request.PurchaseOrderId is null || request.IsDirect;
        var type = isDirect ? TransactionTypeCode.DirectGrn : TransactionTypeCode.Grn;

        await using var transaction = await db.BeginTransactionAsync(ct);

        var grn = new Grn
        {
            GrnNo = await numbers.NextAsync(type, request.GrnDate, ct),
            GrnDate = request.GrnDate,
            SupplierId = request.SupplierId,
            PurchaseOrderId = isDirect ? null : request.PurchaseOrderId,
            IsDirect = isDirect,
            SupplierInvoiceNo = request.SupplierInvoiceNo,
            SupplierInvoiceDate = request.SupplierInvoiceDate,
            DeliveryNoteNo = request.DeliveryNoteNo,
            VehicleNo = request.VehicleNo,
            Remarks = request.Remarks,
            OtherCharges = request.OtherCharges,
            Status = DocumentStatus.Draft
        };

        await BuildLinesAsync(grn, request, ct);

        db.Grns.Add(grn);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("GRN_CREATED", nameof(Grn), grn.Id, grn.GrnNo, ct: ct);
        return Result<long>.Success(grn.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveGrnRequest request, CancellationToken ct = default)
    {
        var grn = await db.Grns.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A GRN can only be edited while it is Draft or Rejected. This one is {grn.Status}.");
        }

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        grn.GrnDate = request.GrnDate;
        grn.SupplierInvoiceNo = request.SupplierInvoiceNo;
        grn.SupplierInvoiceDate = request.SupplierInvoiceDate;
        grn.DeliveryNoteNo = request.DeliveryNoteNo;
        grn.VehicleNo = request.VehicleNo;
        grn.Remarks = request.Remarks;
        grn.OtherCharges = request.OtherCharges;
        grn.Status = DocumentStatus.Draft;

        db.GrnLines.RemoveRange(grn.Lines);
        grn.Lines.Clear();
        await BuildLinesAsync(grn, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("GRN_UPDATED", nameof(Grn), grn.Id, grn.GrnNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var grn = await db.Grns.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status != DocumentStatus.Draft || grn.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                "Only an unposted draft GRN can be deleted. Cancel it instead to keep the trail.");
        }

        db.Grns.Remove(grn);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("GRN_DELETED", nameof(Grn), grn.Id, grn.GrnNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var grn = await db.Grns.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected GRN can be submitted. This one is {grn.Status}.");
        }

        if (grn.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A GRN must have at least one line before it is submitted.");
        }

        // Check the mapping now rather than at posting time, so the user is not told the
        // configuration is wrong only after an approver has already signed.
        var mapping = await gl.CheckMappingAsync(grn.TransactionType, ct);
        if (!mapping.IsComplete)
        {
            var blocking = await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct);
            if (blocking)
            {
                return Result.Fail("GL_MAPPING_MISSING",
                    "This GRN cannot be submitted until the general ledger mapping is complete.",
                    mapping.MissingSlots);
            }
        }

        var initiated = await approvals.InitiateAsync(grn.TransactionType, grn.Id, grn.GrnNo, grn.NetTotal, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        grn.SubmittedOn = clock.UtcNow;
        grn.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            grn.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            await activity.LogAsync("GRN_SUBMITTED", nameof(Grn), grn.Id, grn.GrnNo, ct: ct);
            return Result.Success();
        }

        // Nothing to approve, so the receipt takes effect straight away.
        return await PostAsync(grn, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var grn = await db.Grns.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a GRN awaiting approval can be approved. This one is {grn.Status}.");
        }

        var result = await approvals.ApproveAsync(grn.TransactionType, grn.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value)
        {
            // More levels still to sign; nothing is posted yet.
            await activity.LogAsync("GRN_LEVEL_APPROVED", nameof(Grn), grn.Id, grn.GrnNo, remarks, ct);
            return Result.Success();
        }

        return await PostAsync(grn, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var grn = await db.Grns.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a GRN awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(grn.TransactionType, grn.Id, remarks, ct);
        if (result.IsFailure) return result;

        grn.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("GRN_REJECTED", nameof(Grn), grn.Id, grn.GrnNo, remarks, ct);
        return Result.Success();
    }

    /// <summary>
    /// Reverses a posted receipt: stock movements are backed out at their original costs, the
    /// journal is mirrored, and the order lines give back the quantity they had taken up.
    /// </summary>
    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var grn = await db.Grns.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Id == id, ct);
        if (grn is null) return Result.Fail("NOT_FOUND", "Goods received note not found.");

        if (grn.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This GRN is already cancelled.");
        }

        if (grn.Lines.Any(l => l.ReturnedQuantity > 0))
        {
            return Result.Fail("HAS_RETURNS",
                "Goods from this GRN have already been returned to the supplier. Cancel the returns first.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (grn.IsPosted)
        {
            var stockReversal = await stock.ReverseAsync(
                grn.TransactionType, grn.Id, grn.GrnNo, clock.Now, ct);
            if (stockReversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return stockReversal;
            }

            if (grn.JournalEntryId is { } journalId)
            {
                var glReversal = await gl.ReverseAsync(journalId, $"GRN {grn.GrnNo} cancelled. {reason}", ct);
                if (glReversal.IsFailure)
                {
                    await transaction.RollbackAsync(ct);
                    return Result.Fail(glReversal.ErrorCode!, glReversal.ErrorMessage!, glReversal.Details);
                }
            }

            await ReleasePurchaseOrderQuantitiesAsync(grn, ct);
            grn.IsPosted = false;
        }

        await approvals.CancelAsync(grn.TransactionType, grn.Id, ct);

        grn.Status = DocumentStatus.Cancelled;
        grn.CancelledOn = clock.UtcNow;
        grn.CancelledBy = currentUser.UserId;
        grn.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("GRN_CANCELLED", nameof(Grn), grn.Id, grn.GrnNo, reason, ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<ReturnableGrnLineDto>> GetReturnableLinesAsync(
        long supplierId, CancellationToken ct = default)
        => await db.GrnLines
            .AsNoTracking()
            .Where(l => l.Grn.SupplierId == supplierId
                        && l.Grn.IsPosted
                        && l.Grn.Status != DocumentStatus.Cancelled
                        && l.ReceivedQuantity + l.FreeQuantity > l.ReturnedQuantity)
            .OrderByDescending(l => l.Grn.GrnDate).ThenBy(l => l.LineNo)
            .Select(l => new ReturnableGrnLineDto(
                l.GrnId, l.Grn.GrnNo, l.Grn.GrnDate, l.Id, l.ItemId,
                l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                l.ReceivedQuantity, l.ReturnedQuantity,
                l.ReceivedQuantity + l.FreeQuantity - l.ReturnedQuantity,
                l.UnitCost, l.BatchNo))
            .ToListAsync(ct);

    /// <summary>
    /// Moves stock and posts the journal as one unit. Any failure rolls the whole thing back,
    /// so a receipt can never be half applied.
    /// </summary>
    private async Task<Result> PostAsync(Grn grn, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        var movementType = grn.IsDirect
            ? StockMovementType.DirectGrnReceipt
            : StockMovementType.GrnReceipt;

        var movements = grn.Lines.Select(l => new StockMovementRequest(
            l.ItemId,
            movementType,
            QuantityIn: l.ReceivedQuantity + l.FreeQuantity,
            QuantityOut: 0,
            // Free goods dilute the average, so cost is spread over the total quantity received.
            UnitCost: l.ReceivedQuantity + l.FreeQuantity > 0
                ? Round(l.LineTotal - l.TaxAmount) / (l.ReceivedQuantity + l.FreeQuantity)
                : 0,
            BatchNo: l.BatchNo,
            SourceLineId: l.Id)).ToList();

        var stockResult = await stock.PostAsync(
            grn.TransactionType, grn.Id, grn.GrnNo, clock.Now, movements, ct);

        if (stockResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(stockResult.ErrorCode!, stockResult.ErrorMessage!, stockResult.Details);
        }

        var glResult = await gl.PostAsync(BuildPosting(grn), ct);
        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        await ApplyPurchaseOrderQuantitiesAsync(grn, ct);

        grn.Status = DocumentStatus.Completed;
        grn.ApprovedOn = clock.UtcNow;
        grn.ApprovedBy = currentUser.UserId;
        grn.IsPosted = true;
        grn.PostedOn = clock.UtcNow;
        grn.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("GRN_POSTED", nameof(Grn), grn.Id, grn.GrnNo,
            $"Net total {grn.NetTotal:N2}", ct);

        return Result.Success();
    }

    /// <summary>
    /// Debit stock and recoverable tax, credit the supplier. Value excludes tax because tax is
    /// recoverable and does not belong in the cost of the goods.
    /// </summary>
    private static PostingRequest BuildPosting(Grn grn)
    {
        var goodsValue = Round(grn.SubTotal - grn.DiscountAmount + grn.OtherCharges);

        var lines = new List<PostingLine>
        {
            new(GlMappingSlot.InventoryControl, goodsValue, 0, $"GRN {grn.GrnNo}"),
            new(GlMappingSlot.AccountsPayable, 0, grn.NetTotal, $"GRN {grn.GrnNo}",
                PartyType: PartyType.Supplier, PartyId: grn.SupplierId)
        };

        if (grn.TaxAmount != 0)
        {
            lines.Add(new PostingLine(GlMappingSlot.InputTax, grn.TaxAmount, 0, $"Input tax on {grn.GrnNo}"));
        }

        return new PostingRequest(
            grn.TransactionType, grn.Id, grn.GrnNo, grn.GrnDate,
            $"Goods received from supplier against {grn.GrnNo}", lines);
    }

    /// <summary>Rolls received quantities onto the order lines and advances the order status.</summary>
    private async Task ApplyPurchaseOrderQuantitiesAsync(Grn grn, CancellationToken ct)
    {
        if (grn.PurchaseOrderId is not { } poId) return;

        var lineIds = grn.Lines.Where(l => l.PurchaseOrderLineId is not null)
            .Select(l => l.PurchaseOrderLineId!.Value).ToList();

        var poLines = await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == poId)
            .ToListAsync(ct);

        foreach (var grnLine in grn.Lines.Where(l => l.PurchaseOrderLineId is not null))
        {
            var poLine = poLines.FirstOrDefault(l => l.Id == grnLine.PurchaseOrderLineId);
            if (poLine is null) continue;
            poLine.ReceivedQuantity += grnLine.ReceivedQuantity;
        }

        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == poId, ct);
        if (po is null) return;

        po.Status = poLines.All(l => l.ReceivedQuantity >= l.Quantity)
            ? DocumentStatus.Completed
            : DocumentStatus.PartiallyReceived;
    }

    private async Task ReleasePurchaseOrderQuantitiesAsync(Grn grn, CancellationToken ct)
    {
        if (grn.PurchaseOrderId is not { } poId) return;

        var poLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == poId).ToListAsync(ct);

        foreach (var grnLine in grn.Lines.Where(l => l.PurchaseOrderLineId is not null))
        {
            var poLine = poLines.FirstOrDefault(l => l.Id == grnLine.PurchaseOrderLineId);
            if (poLine is null) continue;
            poLine.ReceivedQuantity = Math.Max(0, poLine.ReceivedQuantity - grnLine.ReceivedQuantity);
        }

        var po = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == poId, ct);
        if (po is null) return;

        po.Status = poLines.Any(l => l.ReceivedQuantity > 0)
            ? DocumentStatus.PartiallyReceived
            : DocumentStatus.Approved;
    }

    private async Task<Result> ValidateAsync(SaveGrnRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.ReceivedQuantity <= 0 && l.FreeQuantity <= 0))
            errors.Add("Every line must have a received or free quantity above zero.");
        if (request.Lines.Any(l => l.UnitCost < 0)) errors.Add("A unit cost cannot be negative.");

        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId && s.IsActive, ct))
            errors.Add("The selected supplier does not exist or is inactive.");

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var stockItems = await db.Items
            .Where(i => itemIds.Contains(i.Id) && i.IsActive)
            .Select(i => new { i.Id, i.IsStockItem })
            .ToListAsync(ct);

        foreach (var missing in itemIds.Except(stockItems.Select(i => i.Id)))
        {
            errors.Add($"Item {missing} does not exist or is inactive.");
        }

        if (request.PurchaseOrderId is { } poId)
        {
            var po = await db.PurchaseOrders
                .Where(p => p.Id == poId)
                .Select(p => new { p.Status, p.SupplierId })
                .FirstOrDefaultAsync(ct);

            if (po is null)
            {
                errors.Add("The selected purchase order does not exist.");
            }
            else
            {
                if (po.SupplierId != request.SupplierId)
                    errors.Add("The purchase order belongs to a different supplier.");

                if (po.Status is not (DocumentStatus.Approved or DocumentStatus.PartiallyReceived))
                    errors.Add($"Goods cannot be received against a purchase order that is {po.Status}.");
            }

            await ValidateAgainstOrderLinesAsync(request, existingId, errors, ct);
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The goods received note could not be saved.", errors);
    }

    /// <summary>
    /// Blocks over-receipt against an order. Quantity already on this same GRN is excluded from
    /// the comparison when editing, otherwise a straight re-save would look like a duplicate.
    /// </summary>
    private async Task ValidateAgainstOrderLinesAsync(
        SaveGrnRequest request, long? existingId, List<string> errors, CancellationToken ct)
    {
        var orderLineIds = request.Lines
            .Where(l => l.PurchaseOrderLineId is not null)
            .Select(l => l.PurchaseOrderLineId!.Value).Distinct().ToList();

        if (orderLineIds.Count == 0) return;

        var orderLines = await db.PurchaseOrderLines
            .Where(l => orderLineIds.Contains(l.Id))
            .Select(l => new { l.Id, l.Quantity, l.ReceivedQuantity, l.Item.ItemName })
            .ToDictionaryAsync(l => l.Id, ct);

        var alreadyOnThisGrn = existingId is { } id
            ? await db.GrnLines
                .Where(l => l.GrnId == id && l.PurchaseOrderLineId != null)
                .GroupBy(l => l.PurchaseOrderLineId!.Value)
                .Select(g => new { LineId = g.Key, Quantity = g.Sum(x => x.ReceivedQuantity) })
                .ToDictionaryAsync(x => x.LineId, x => x.Quantity, ct)
            : [];

        foreach (var line in request.Lines.Where(l => l.PurchaseOrderLineId is not null))
        {
            var lineId = line.PurchaseOrderLineId!.Value;
            if (!orderLines.TryGetValue(lineId, out var orderLine))
            {
                errors.Add($"Purchase order line {lineId} does not exist.");
                continue;
            }

            var previouslyCounted = alreadyOnThisGrn.GetValueOrDefault(lineId);
            var outstanding = orderLine.Quantity - orderLine.ReceivedQuantity + previouslyCounted;

            if (line.ReceivedQuantity > outstanding)
            {
                errors.Add(
                    $"{orderLine.ItemName}: receiving {line.ReceivedQuantity:N3} exceeds the outstanding {outstanding:N3} on the order.");
            }
        }
    }

    private async Task BuildLinesAsync(Grn grn, SaveGrnRequest request, CancellationToken ct)
    {
        var taxCodeIds = request.Lines.Where(l => l.TaxCodeId is not null)
            .Select(l => l.TaxCodeId!.Value).Distinct().ToList();

        var taxRates = await db.TaxCodes
            .Where(t => taxCodeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Rate, ct);

        var orderLineIds = request.Lines.Where(l => l.PurchaseOrderLineId is not null)
            .Select(l => l.PurchaseOrderLineId!.Value).Distinct().ToList();

        var orderedQuantities = orderLineIds.Count > 0
            ? await db.PurchaseOrderLines
                .Where(l => orderLineIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.Quantity, ct)
            : [];

        var lineNo = 1;
        decimal subTotal = 0, discountTotal = 0, taxTotal = 0;

        foreach (var line in request.Lines)
        {
            var gross = Round(line.ReceivedQuantity * line.UnitCost);
            var discount = Round(gross * line.DiscountPercent / 100m);
            var net = gross - discount;

            var taxRate = line.TaxCodeId is { } id && taxRates.TryGetValue(id, out var rate) ? rate : 0;
            var tax = Round(net * taxRate / 100m);

            grn.Lines.Add(new GrnLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                PurchaseOrderLineId = line.PurchaseOrderLineId,
                OrderedQuantity = line.PurchaseOrderLineId is { } poLineId
                    ? orderedQuantities.GetValueOrDefault(poLineId)
                    : 0,
                ReceivedQuantity = line.ReceivedQuantity,
                FreeQuantity = line.FreeQuantity,
                UnitCost = line.UnitCost,
                DiscountPercent = line.DiscountPercent,
                DiscountAmount = discount,
                TaxCodeId = line.TaxCodeId,
                TaxPercent = taxRate,
                TaxAmount = tax,
                LineTotal = net + tax,
                BatchNo = line.BatchNo,
                ExpiryDate = line.ExpiryDate,
                Remarks = line.Remarks
            });

            subTotal += gross;
            discountTotal += discount;
            taxTotal += tax;
        }

        grn.SubTotal = Round(subTotal);
        grn.DiscountAmount = Round(discountTotal);
        grn.TaxAmount = Round(taxTotal);
        grn.NetTotal = Round(subTotal - discountTotal + taxTotal + request.OtherCharges);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
