using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Procurement;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Procurement;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Procurement;

public interface ISupplierReturnService
{
    Task<PagedResult<SupplierReturnListDto>> GetPagedAsync(SupplierReturnQuery query, CancellationToken ct = default);
    Task<SupplierReturnDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveSupplierReturnRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveSupplierReturnRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
}

/// <summary>
/// Goods sent back to a supplier.
///
/// Each line points at the GRN line it reverses, which does two things: the stock comes out at
/// the cost it went in at rather than at today's average, and the debit note reconciles exactly
/// against the supplier invoice that charged for it.
/// </summary>
public sealed class SupplierReturnService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : ISupplierReturnService
{
    private const TransactionTypeCode Type = TransactionTypeCode.SupplierReturn;

    public async Task<PagedResult<SupplierReturnListDto>> GetPagedAsync(
        SupplierReturnQuery query, CancellationToken ct = default)
    {
        var source = db.SupplierReturns.AsNoTracking();

        if (query.SupplierId is { } supplierId) source = source.Where(r => r.SupplierId == supplierId);
        if (query.GrnId is { } grnId) source = source.Where(r => r.GrnId == grnId);
        if (query.Status is { } status) source = source.Where(r => (int)r.Status == status);
        if (query.FromDate is { } from) source = source.Where(r => r.ReturnDate >= from);
        if (query.ToDate is { } to) source = source.Where(r => r.ReturnDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(r => r.ReturnNo.Contains(term) || r.Supplier.SupplierName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(r => new SupplierReturnListDto(
                r.Id, r.ReturnNo, r.ReturnDate, r.SupplierId, r.Supplier.SupplierName,
                r.GrnId, r.Grn != null ? r.Grn.GrnNo : null,
                r.NetTotal, (int)r.Status, r.Status.ToString(), r.IsPosted, r.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<SupplierReturnListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<SupplierReturnDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new
            {
                r.Id, r.ReturnNo, r.ReturnDate, r.SupplierId,
                SupplierName = r.Supplier.SupplierName,
                r.GrnId, GrnNo = r.Grn != null ? r.Grn.GrnNo : null,
                r.Reason, r.DebitNoteNo, r.Remarks,
                r.SubTotal, r.TaxAmount, r.NetTotal,
                r.Status, r.IsPosted, r.PostedOn, r.JournalEntryId, r.CancelReason,
                Lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new SupplierReturnLineDto(
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName, l.Item.Unit.Name,
                    l.GrnLineId, l.Quantity, l.UnitCost, l.TaxAmount, l.LineTotal, l.Remarks)).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (ret is null) return null;

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new SupplierReturnDetailDto(
            ret.Id, ret.ReturnNo, ret.ReturnDate, ret.SupplierId, ret.SupplierName,
            ret.GrnId, ret.GrnNo, ret.Reason, ret.DebitNoteNo, ret.Remarks,
            ret.SubTotal, ret.TaxAmount, ret.NetTotal,
            (int)ret.Status, ret.Status.ToString(), ret.IsPosted, ret.PostedOn, ret.JournalEntryId,
            ret.CancelReason, ret.Lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SaveSupplierReturnRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var ret = new SupplierReturn
        {
            ReturnNo = await numbers.NextAsync(Type, request.ReturnDate, ct),
            ReturnDate = request.ReturnDate,
            SupplierId = request.SupplierId,
            GrnId = request.GrnId,
            Reason = request.Reason,
            DebitNoteNo = request.DebitNoteNo,
            Remarks = request.Remarks,
            Status = DocumentStatus.Draft
        };

        BuildLines(ret, request);

        db.SupplierReturns.Add(ret);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SUPPLIER_RETURN_CREATED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, ct: ct);
        return Result<long>.Success(ret.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveSupplierReturnRequest request, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A supplier return can only be edited while it is Draft or Rejected. This one is {ret.Status}.");
        }

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        ret.ReturnDate = request.ReturnDate;
        ret.GrnId = request.GrnId;
        ret.Reason = request.Reason;
        ret.DebitNoteNo = request.DebitNoteNo;
        ret.Remarks = request.Remarks;
        ret.Status = DocumentStatus.Draft;

        db.SupplierReturnLines.RemoveRange(ret.Lines);
        ret.Lines.Clear();
        BuildLines(ret, request);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SUPPLIER_RETURN_UPDATED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status != DocumentStatus.Draft || ret.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft supplier return can be deleted.");
        }

        db.SupplierReturns.Remove(ret);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SUPPLIER_RETURN_DELETED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected supplier return can be submitted. This one is {ret.Status}.");
        }

        if (ret.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A supplier return must have at least one line.");
        }

        // Stock has to be there now, not just when the last approver gets round to it.
        var availability = await stock.CheckAvailabilityAsync(
            ret.Lines.Select(l => (l.ItemId, l.Quantity)).ToList(), ct);
        if (availability.IsFailure) return availability;

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This supplier return cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var initiated = await approvals.InitiateAsync(Type, ret.Id, ret.ReturnNo, ret.NetTotal, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        ret.SubmittedOn = clock.UtcNow;
        ret.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            ret.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            await activity.LogAsync("SUPPLIER_RETURN_SUBMITTED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, ct: ct);
            return Result.Success();
        }

        return await PostAsync(ret, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a supplier return awaiting approval can be approved. This one is {ret.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, ret.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value)
        {
            await activity.LogAsync("SUPPLIER_RETURN_LEVEL_APPROVED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, remarks, ct);
            return Result.Success();
        }

        return await PostAsync(ret, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a supplier return awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, ret.Id, remarks, ct);
        if (result.IsFailure) return result;

        ret.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SUPPLIER_RETURN_REJECTED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var ret = await db.SupplierReturns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null) return Result.Fail("NOT_FOUND", "Supplier return not found.");

        if (ret.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This supplier return is already cancelled.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (ret.IsPosted)
        {
            var stockReversal = await stock.ReverseAsync(Type, ret.Id, ret.ReturnNo, clock.Now, ct);
            if (stockReversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return stockReversal;
            }

            if (ret.JournalEntryId is { } journalId)
            {
                var glReversal = await gl.ReverseAsync(journalId, $"Supplier return {ret.ReturnNo} cancelled. {reason}", ct);
                if (glReversal.IsFailure)
                {
                    await transaction.RollbackAsync(ct);
                    return Result.Fail(glReversal.ErrorCode!, glReversal.ErrorMessage!, glReversal.Details);
                }
            }

            await AdjustGrnReturnedQuantitiesAsync(ret, reverse: true, ct);
            ret.IsPosted = false;
        }

        await approvals.CancelAsync(Type, ret.Id, ct);

        ret.Status = DocumentStatus.Cancelled;
        ret.CancelledOn = clock.UtcNow;
        ret.CancelledBy = currentUser.UserId;
        ret.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SUPPLIER_RETURN_CANCELLED", nameof(SupplierReturn), ret.Id, ret.ReturnNo, reason, ct);
        return Result.Success();
    }

    private async Task<Result> PostAsync(SupplierReturn ret, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        // UnitCost is carried through so the movement is valued at the original receipt cost.
        var movements = ret.Lines.Select(l => new StockMovementRequest(
            l.ItemId,
            StockMovementType.SupplierReturnOut,
            QuantityIn: 0,
            QuantityOut: l.Quantity,
            UnitCost: l.UnitCost,
            SourceLineId: l.Id)).ToList();

        var stockResult = await stock.PostAsync(Type, ret.Id, ret.ReturnNo, clock.Now, movements, ct);
        if (stockResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(stockResult.ErrorCode!, stockResult.ErrorMessage!, stockResult.Details);
        }

        var glResult = await gl.PostAsync(BuildPosting(ret), ct);
        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        await AdjustGrnReturnedQuantitiesAsync(ret, reverse: false, ct);

        ret.Status = DocumentStatus.Completed;
        ret.ApprovedOn = clock.UtcNow;
        ret.ApprovedBy = currentUser.UserId;
        ret.IsPosted = true;
        ret.PostedOn = clock.UtcNow;
        ret.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SUPPLIER_RETURN_POSTED", nameof(SupplierReturn), ret.Id, ret.ReturnNo,
            $"Net total {ret.NetTotal:N2}", ct);

        return Result.Success();
    }

    /// <summary>Debit the supplier, credit stock and give back the tax that was reclaimed.</summary>
    private static PostingRequest BuildPosting(SupplierReturn ret)
    {
        var lines = new List<PostingLine>
        {
            new(GlMappingSlot.AccountsPayable, ret.NetTotal, 0, $"Supplier return {ret.ReturnNo}",
                PartyType: PartyType.Supplier, PartyId: ret.SupplierId),
            new(GlMappingSlot.InventoryControl, 0, ret.SubTotal, $"Supplier return {ret.ReturnNo}")
        };

        if (ret.TaxAmount != 0)
        {
            lines.Add(new PostingLine(GlMappingSlot.InputTax, 0, ret.TaxAmount,
                $"Input tax reversed on {ret.ReturnNo}"));
        }

        return new PostingRequest(
            Type, ret.Id, ret.ReturnNo, ret.ReturnDate,
            $"Goods returned to supplier against {ret.ReturnNo}", lines);
    }

    /// <summary>
    /// Keeps the returned tally on the GRN line in step, which is what stops the same goods
    /// being returned twice.
    /// </summary>
    private async Task AdjustGrnReturnedQuantitiesAsync(SupplierReturn ret, bool reverse, CancellationToken ct)
    {
        var grnLineIds = ret.Lines.Where(l => l.GrnLineId is not null)
            .Select(l => l.GrnLineId!.Value).ToList();

        if (grnLineIds.Count == 0) return;

        var grnLines = await db.GrnLines.Where(l => grnLineIds.Contains(l.Id)).ToListAsync(ct);

        foreach (var line in ret.Lines.Where(l => l.GrnLineId is not null))
        {
            var grnLine = grnLines.FirstOrDefault(g => g.Id == line.GrnLineId);
            if (grnLine is null) continue;

            grnLine.ReturnedQuantity = reverse
                ? Math.Max(0, grnLine.ReturnedQuantity - line.Quantity)
                : grnLine.ReturnedQuantity + line.Quantity;
        }
    }

    private async Task<Result> ValidateAsync(
        SaveSupplierReturnRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");

        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId && s.IsActive, ct))
            errors.Add("The selected supplier does not exist or is inactive.");

        var grnLineIds = request.Lines.Where(l => l.GrnLineId is not null)
            .Select(l => l.GrnLineId!.Value).Distinct().ToList();

        if (grnLineIds.Count > 0)
        {
            var grnLines = await db.GrnLines
                .Where(l => grnLineIds.Contains(l.Id))
                .Select(l => new
                {
                    l.Id, l.ReceivedQuantity, l.FreeQuantity, l.ReturnedQuantity,
                    ItemName = l.Item.ItemName, SupplierId = l.Grn.SupplierId
                })
                .ToDictionaryAsync(l => l.Id, ct);

            // When editing, this return's own quantity must not count against itself.
            var alreadyOnThisReturn = existingId is { } id
                ? await db.SupplierReturnLines
                    .Where(l => l.SupplierReturnId == id && l.GrnLineId != null)
                    .GroupBy(l => l.GrnLineId!.Value)
                    .Select(g => new { LineId = g.Key, Quantity = g.Sum(x => x.Quantity) })
                    .ToDictionaryAsync(x => x.LineId, x => x.Quantity, ct)
                : [];

            foreach (var line in request.Lines.Where(l => l.GrnLineId is not null))
            {
                var lineId = line.GrnLineId!.Value;
                if (!grnLines.TryGetValue(lineId, out var grnLine))
                {
                    errors.Add($"GRN line {lineId} does not exist.");
                    continue;
                }

                if (grnLine.SupplierId != request.SupplierId)
                {
                    errors.Add($"GRN line {lineId} belongs to a different supplier.");
                    continue;
                }

                var previouslyCounted = alreadyOnThisReturn.GetValueOrDefault(lineId);
                var returnable = grnLine.ReceivedQuantity + grnLine.FreeQuantity
                                 - grnLine.ReturnedQuantity + previouslyCounted;

                if (line.Quantity > returnable)
                {
                    errors.Add(
                        $"{grnLine.ItemName}: returning {line.Quantity:N3} exceeds the {returnable:N3} still available on that receipt.");
                }
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The supplier return could not be saved.", errors);
    }

    private static void BuildLines(SupplierReturn ret, SaveSupplierReturnRequest request)
    {
        var lineNo = 1;
        decimal subTotal = 0, taxTotal = 0;

        foreach (var line in request.Lines)
        {
            var net = Round(line.Quantity * line.UnitCost);

            ret.Lines.Add(new SupplierReturnLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                GrnLineId = line.GrnLineId,
                Quantity = line.Quantity,
                UnitCost = line.UnitCost,
                TaxAmount = line.TaxAmount,
                LineTotal = net + line.TaxAmount,
                Remarks = line.Remarks
            });

            subTotal += net;
            taxTotal += line.TaxAmount;
        }

        ret.SubTotal = Round(subTotal);
        ret.TaxAmount = Round(taxTotal);
        ret.NetTotal = Round(subTotal + taxTotal);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
