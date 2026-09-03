using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Procurement;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Procurement;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Procurement;

public interface IDamageNoteService
{
    Task<PagedResult<DamageNoteListDto>> GetPagedAsync(DamageNoteQuery query, CancellationToken ct = default);
    Task<DamageNoteDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveDamageNoteRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveDamageNoteRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
}

/// <summary>
/// Writes damaged stock off against a reason.
///
/// Unlike a supplier return there is no counterparty to charge, so the value lands in an
/// expense account and shows up directly in the profit and loss. Cost is taken from the
/// weighted average at approval time rather than at entry time, so a note that sits waiting
/// for a signature is valued at what the stock is actually worth when it leaves.
/// </summary>
public sealed class DamageNoteService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IStockPostingService stock,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IDamageNoteService
{
    private const TransactionTypeCode Type = TransactionTypeCode.DamageNote;

    public async Task<PagedResult<DamageNoteListDto>> GetPagedAsync(
        DamageNoteQuery query, CancellationToken ct = default)
    {
        var source = db.DamageNotes.AsNoTracking();

        if (query.DamageReasonId is { } reasonId) source = source.Where(d => d.DamageReasonId == reasonId);
        if (query.Status is { } status) source = source.Where(d => (int)d.Status == status);
        if (query.FromDate is { } from) source = source.Where(d => d.DamageDate >= from);
        if (query.ToDate is { } to) source = source.Where(d => d.DamageDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(d => d.DamageNoteNo.Contains(term) || d.DamageReason.Name.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(d => d.DamageDate).ThenByDescending(d => d.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(d => new DamageNoteListDto(
                d.Id, d.DamageNoteNo, d.DamageDate, d.DamageReasonId, d.DamageReason.Name,
                d.Supplier != null ? d.Supplier.SupplierName : null,
                d.TotalValue, (int)d.Status, d.Status.ToString(), d.IsPosted, d.CreatedOn))
            .ToListAsync(ct);

        return PagedResult<DamageNoteListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<DamageNoteDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var note = await db.DamageNotes
            .AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new
            {
                d.Id, d.DamageNoteNo, d.DamageDate, d.DamageReasonId,
                DamageReasonName = d.DamageReason.Name,
                d.GrnId, GrnNo = d.Grn != null ? d.Grn.GrnNo : null,
                d.SupplierId, SupplierName = d.Supplier != null ? d.Supplier.SupplierName : null,
                d.ReportedBy, d.Remarks, d.TotalValue,
                d.Status, d.IsPosted, d.PostedOn, d.JournalEntryId, d.CancelReason,
                Lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new
                {
                    l.Id, l.LineNo, l.ItemId, l.Item.ItemCode, l.Item.ItemName,
                    UnitName = l.Item.Unit.Name,
                    l.Quantity, l.UnitCost, l.LineTotal, l.BatchNo, l.Remarks
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (note is null) return null;

        // Show live stock beside each line so a reviewer can see whether the write-off is possible.
        var itemIds = note.Lines.Select(l => l.ItemId).ToList();
        var available = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => b.QuantityOnHand, ct);

        var lines = note.Lines.Select(l => new DamageNoteLineDto(
            l.Id, l.LineNo, l.ItemId, l.ItemCode, l.ItemName, l.UnitName,
            l.Quantity, l.UnitCost, l.LineTotal,
            available.GetValueOrDefault(l.ItemId), l.BatchNo, l.Remarks)).ToList();

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new DamageNoteDetailDto(
            note.Id, note.DamageNoteNo, note.DamageDate, note.DamageReasonId, note.DamageReasonName,
            note.GrnId, note.GrnNo, note.SupplierId, note.SupplierName,
            note.ReportedBy, note.Remarks, note.TotalValue,
            (int)note.Status, note.Status.ToString(), note.IsPosted, note.PostedOn, note.JournalEntryId,
            note.CancelReason, lines, approval);
    }

    public async Task<Result<long>> CreateAsync(SaveDamageNoteRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var note = new DamageNote
        {
            DamageNoteNo = await numbers.NextAsync(Type, request.DamageDate, ct),
            DamageDate = request.DamageDate,
            DamageReasonId = request.DamageReasonId,
            GrnId = request.GrnId,
            SupplierId = request.SupplierId,
            ReportedBy = request.ReportedBy,
            Remarks = request.Remarks,
            Status = DocumentStatus.Draft
        };

        await BuildLinesAsync(note, request, ct);

        db.DamageNotes.Add(note);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DAMAGE_NOTE_CREATED", nameof(DamageNote), note.Id, note.DamageNoteNo, ct: ct);
        return Result<long>.Success(note.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveDamageNoteRequest request, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"A damage note can only be edited while it is Draft or Rejected. This one is {note.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        note.DamageDate = request.DamageDate;
        note.DamageReasonId = request.DamageReasonId;
        note.GrnId = request.GrnId;
        note.SupplierId = request.SupplierId;
        note.ReportedBy = request.ReportedBy;
        note.Remarks = request.Remarks;
        note.Status = DocumentStatus.Draft;

        db.DamageNoteLines.RemoveRange(note.Lines);
        note.Lines.Clear();
        await BuildLinesAsync(note, request, ct);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DAMAGE_NOTE_UPDATED", nameof(DamageNote), note.Id, note.DamageNoteNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status != DocumentStatus.Draft || note.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft damage note can be deleted.");
        }

        db.DamageNotes.Remove(note);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DAMAGE_NOTE_DELETED", nameof(DamageNote), note.Id, note.DamageNoteNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected damage note can be submitted. This one is {note.Status}.");
        }

        if (note.Lines.Count == 0)
        {
            return Result.Fail("NO_LINES", "A damage note must have at least one line.");
        }

        var availability = await stock.CheckAvailabilityAsync(
            note.Lines.Select(l => (l.ItemId, l.Quantity)).ToList(), ct);
        if (availability.IsFailure) return availability;

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This damage note cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var initiated = await approvals.InitiateAsync(Type, note.Id, note.DamageNoteNo, note.TotalValue, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        note.SubmittedOn = clock.UtcNow;
        note.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            note.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            await activity.LogAsync("DAMAGE_NOTE_SUBMITTED", nameof(DamageNote), note.Id, note.DamageNoteNo, ct: ct);
            return Result.Success();
        }

        return await PostAsync(note, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a damage note awaiting approval can be approved. This one is {note.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, note.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value)
        {
            await activity.LogAsync("DAMAGE_NOTE_LEVEL_APPROVED", nameof(DamageNote), note.Id, note.DamageNoteNo, remarks, ct);
            return Result.Success();
        }

        return await PostAsync(note, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a damage note awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, note.Id, remarks, ct);
        if (result.IsFailure) return result;

        note.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("DAMAGE_NOTE_REJECTED", nameof(DamageNote), note.Id, note.DamageNoteNo, remarks, ct);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var note = await db.DamageNotes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (note is null) return Result.Fail("NOT_FOUND", "Damage note not found.");

        if (note.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This damage note is already cancelled.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (note.IsPosted)
        {
            var stockReversal = await stock.ReverseAsync(Type, note.Id, note.DamageNoteNo, clock.Now, ct);
            if (stockReversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return stockReversal;
            }

            if (note.JournalEntryId is { } journalId)
            {
                var glReversal = await gl.ReverseAsync(journalId, $"Damage note {note.DamageNoteNo} cancelled. {reason}", ct);
                if (glReversal.IsFailure)
                {
                    await transaction.RollbackAsync(ct);
                    return Result.Fail(glReversal.ErrorCode!, glReversal.ErrorMessage!, glReversal.Details);
                }
            }

            note.IsPosted = false;
        }

        await approvals.CancelAsync(Type, note.Id, ct);

        note.Status = DocumentStatus.Cancelled;
        note.CancelledOn = clock.UtcNow;
        note.CancelledBy = currentUser.UserId;
        note.CancelReason = reason;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DAMAGE_NOTE_CANCELLED", nameof(DamageNote), note.Id, note.DamageNoteNo, reason, ct);
        return Result.Success();
    }

    private async Task<Result> PostAsync(DamageNote note, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        // Unit cost is left at zero so the ledger applies the average in force right now.
        var movements = note.Lines.Select(l => new StockMovementRequest(
            l.ItemId,
            StockMovementType.DamageWriteOff,
            QuantityIn: 0,
            QuantityOut: l.Quantity,
            UnitCost: 0,
            BatchNo: l.BatchNo,
            SourceLineId: l.Id)).ToList();

        var stockResult = await stock.PostAsync(Type, note.Id, note.DamageNoteNo, clock.Now, movements, ct);
        if (stockResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(stockResult.ErrorCode!, stockResult.ErrorMessage!, stockResult.Details);
        }

        // Take the costs the ledger actually applied back onto the lines, so the printed note
        // and the journal agree to the cent.
        foreach (var applied in stockResult.Value!.Lines)
        {
            var line = note.Lines.FirstOrDefault(l => l.Id == applied.SourceLineId);
            if (line is null) continue;
            line.UnitCost = applied.UnitCost;
            line.LineTotal = applied.TotalCost;
        }

        note.TotalValue = Round(note.Lines.Sum(l => l.LineTotal));

        var glResult = await gl.PostAsync(new PostingRequest(
            Type, note.Id, note.DamageNoteNo, note.DamageDate,
            $"Damaged stock written off on {note.DamageNoteNo}",
            [
                new PostingLine(GlMappingSlot.DamageWriteOff, note.TotalValue, 0, $"Damage {note.DamageNoteNo}"),
                new PostingLine(GlMappingSlot.InventoryControl, 0, note.TotalValue, $"Damage {note.DamageNoteNo}")
            ]), ct);

        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        note.Status = DocumentStatus.Completed;
        note.ApprovedOn = clock.UtcNow;
        note.ApprovedBy = currentUser.UserId;
        note.IsPosted = true;
        note.PostedOn = clock.UtcNow;
        note.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("DAMAGE_NOTE_POSTED", nameof(DamageNote), note.Id, note.DamageNoteNo,
            $"Written off {note.TotalValue:N2}", ct);

        return Result.Success();
    }

    private async Task<Result> ValidateAsync(SaveDamageNoteRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Lines.Count == 0) errors.Add("At least one line is required.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every line must have a quantity above zero.");

        if (!await db.DamageReasons.AnyAsync(r => r.Id == request.DamageReasonId && r.IsActive, ct))
            errors.Add("The selected damage reason does not exist or is inactive.");

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var stockItems = await db.Items
            .Where(i => itemIds.Contains(i.Id) && i.IsActive && i.IsStockItem)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in itemIds.Except(stockItems))
        {
            errors.Add($"Item {missing} does not exist, is inactive, or is not a stock item.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The damage note could not be saved.", errors);
    }

    /// <summary>
    /// Values the lines at the average cost as it stands now. The figure is provisional and is
    /// replaced with what the ledger actually applied when the note is posted.
    /// </summary>
    private async Task BuildLinesAsync(DamageNote note, SaveDamageNoteRequest request, CancellationToken ct)
    {
        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();

        var costs = await db.StockBalances
            .Where(b => itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => b.AverageCost, ct);

        var standardCosts = await db.Items
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.StandardCost, ct);

        var lineNo = 1;
        decimal total = 0;

        foreach (var line in request.Lines)
        {
            var cost = costs.GetValueOrDefault(line.ItemId);
            if (cost <= 0) cost = standardCosts.GetValueOrDefault(line.ItemId);

            var lineTotal = Round(line.Quantity * cost);

            note.Lines.Add(new DamageNoteLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                UnitCost = cost,
                LineTotal = lineTotal,
                BatchNo = line.BatchNo,
                Remarks = line.Remarks
            });

            total += lineTotal;
        }

        note.TotalValue = Round(total);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
