using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Finance;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Finance;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Finance;

public interface IInvoiceService
{
    Task<PagedResult<InvoiceListDto>> GetPagedAsync(InvoiceQuery query, CancellationToken ct = default);
    Task<InvoiceDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreatePurchaseInvoiceAsync(CreatePurchaseInvoiceRequest request, CancellationToken ct = default);
    Task<Result<long>> CreateSalesInvoiceAsync(CreateSalesInvoiceRequest request, CancellationToken ct = default);
    Task<Result> ResolveMatchAsync(long id, MatchInvoiceRequest request, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
    Task<IReadOnlyList<OutstandingInvoiceDto>> GetOutstandingAsync(
        int partyType, long partyId, bool isPurchase, CancellationToken ct = default);
}

/// <summary>
/// Invoices for both directions.
///
/// A purchase invoice is raised from a GRN and compared against what was received. Any variance
/// is recorded and flagged rather than silently absorbed, because a supplier billing more than
/// they delivered is exactly the thing an ERP exists to catch. A sales invoice comes from a
/// dispatch, where the receivable was already recognised, so invoicing only names the debt.
/// </summary>
public sealed class InvoiceService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IInvoiceService
{
    /// <summary>Variance below this is rounding, not a dispute, so it matches automatically.</summary>
    private const decimal MatchToleranceAmount = 1.00m;

    public async Task<PagedResult<InvoiceListDto>> GetPagedAsync(
        InvoiceQuery query, CancellationToken ct = default)
    {
        var source = db.Invoices.AsNoTracking();

        if (query.InvoiceType is { } type) source = source.Where(i => (int)i.InvoiceType == type);
        if (query.PartyId is { } partyId) source = source.Where(i => i.PartyId == partyId);
        if (query.MatchStatus is { } match) source = source.Where(i => (int)i.MatchStatus == match);
        if (query.Status is { } status) source = source.Where(i => (int)i.Status == status);
        if (query.FromDate is { } from) source = source.Where(i => i.InvoiceDate >= from);
        if (query.ToDate is { } to) source = source.Where(i => i.InvoiceDate <= to);
        if (query.UnpaidOnly == true) source = source.Where(i => i.PaidAmount < i.NetTotal);

        var today = clock.Today;
        if (query.OverdueOnly == true)
        {
            source = source.Where(i => i.DueDate != null && i.DueDate < today && i.PaidAmount < i.NetTotal);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(i =>
                i.InvoiceNo.Contains(term) ||
                i.PartyName.Contains(term) ||
                (i.ExternalInvoiceNo != null && i.ExternalInvoiceNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(i => new InvoiceListDto(
                i.Id, i.InvoiceNo, (int)i.InvoiceType, i.InvoiceType.ToString(),
                i.InvoiceDate, i.DueDate, i.PartyName, i.ExternalInvoiceNo, i.SourceDocumentNo,
                i.NetTotal, i.PaidAmount, i.NetTotal - i.PaidAmount,
                (int)i.MatchStatus, i.MatchStatus.ToString(),
                (int)i.Status, i.Status.ToString(),
                i.DueDate != null && i.DueDate < today && i.PaidAmount < i.NetTotal
                    ? today.DayNumber - i.DueDate.Value.DayNumber
                    : 0))
            .ToListAsync(ct);

        return PagedResult<InvoiceListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<InvoiceDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Invoices
            .AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new InvoiceDetailDto(
                i.Id, i.InvoiceNo, (int)i.InvoiceType, i.InvoiceType.ToString(),
                i.InvoiceDate, i.DueDate, (int)i.PartyType, i.PartyId, i.PartyName,
                i.ExternalInvoiceNo,
                i.SourceTransactionType == null ? null : (int)i.SourceTransactionType,
                i.SourceDocumentId, i.SourceDocumentNo,
                i.SubTotal, i.DiscountAmount, i.TaxAmount, i.NetTotal, i.PaidAmount,
                i.NetTotal - i.PaidAmount,
                (int)i.MatchStatus, i.MatchStatus.ToString(), i.MatchVariance, i.MatchRemarks,
                (int)i.Status, i.Status.ToString(), i.IsPosted, i.JournalEntryId, i.Remarks,
                i.Lines.OrderBy(l => l.LineNo).Select(l => new InvoiceLineDto(
                    l.Id, l.LineNo, l.ItemId,
                    db.Items.Where(x => x.Id == l.ItemId).Select(x => x.ItemCode).FirstOrDefault(),
                    l.Description, l.Quantity, l.UnitPrice, l.DiscountAmount, l.TaxAmount, l.LineTotal)).ToList(),
                i.Allocations.Select(a => new InvoiceAllocationDto(
                    a.PaymentId, a.Payment.PaymentNo, a.Payment.PaymentDate, a.Amount)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreatePurchaseInvoiceAsync(
        CreatePurchaseInvoiceRequest request, CancellationToken ct = default)
    {
        var grn = await db.Grns
            .Include(g => g.Lines)
            .FirstOrDefaultAsync(g => g.Id == request.GrnId, ct);

        if (grn is null) return Result<long>.Fail("NOT_FOUND", "The goods received note was not found.");

        if (!grn.IsPosted || grn.Status == DocumentStatus.Cancelled)
        {
            return Result<long>.Fail("INVALID_DOCUMENT_STATE",
                "An invoice can only be raised against a posted GRN.");
        }

        if (await db.Invoices.AnyAsync(
                i => i.SourceTransactionType == grn.TransactionType
                     && i.SourceDocumentId == grn.Id
                     && i.Status != DocumentStatus.Cancelled, ct))
        {
            return Result<long>.Fail("DUPLICATE", $"An invoice has already been raised against {grn.GrnNo}.");
        }

        if (request.InvoicedAmount <= 0)
        {
            return Result<long>.Fail("INVALID_AMOUNT", "The invoiced amount must be above zero.");
        }

        var supplier = await db.Suppliers
            .Where(s => s.Id == grn.SupplierId)
            .Select(s => new { s.SupplierName, s.CreditDays })
            .FirstAsync(ct);

        await using var transaction = await db.BeginTransactionAsync(ct);

        // Compare what the supplier billed against what was actually received.
        var variance = Round(request.InvoicedAmount - grn.NetTotal);
        var matchStatus = Math.Abs(variance) <= MatchToleranceAmount
            ? MatchStatus.Matched
            : MatchStatus.Mismatched;

        var invoice = new Invoice
        {
            InvoiceNo = await numbers.NextAsync(TransactionTypeCode.PurchaseInvoice, request.InvoiceDate, ct),
            InvoiceType = InvoiceType.Purchase,
            InvoiceDate = request.InvoiceDate,
            DueDate = request.DueDate ?? request.InvoiceDate.AddDays(supplier.CreditDays),
            PartyType = PartyType.Supplier,
            PartyId = grn.SupplierId,
            PartyName = supplier.SupplierName,
            ExternalInvoiceNo = request.ExternalInvoiceNo,
            SourceTransactionType = grn.TransactionType,
            SourceDocumentId = grn.Id,
            SourceDocumentNo = grn.GrnNo,
            SubTotal = grn.SubTotal,
            DiscountAmount = grn.DiscountAmount,
            TaxAmount = grn.TaxAmount,
            NetTotal = request.InvoicedAmount,
            MatchStatus = matchStatus,
            MatchVariance = variance,
            Status = DocumentStatus.Completed,
            Remarks = request.Remarks
        };

        var lineNo = 1;
        foreach (var line in grn.Lines)
        {
            var itemName = await db.Items.Where(i => i.Id == line.ItemId)
                .Select(i => i.ItemName).FirstAsync(ct);

            invoice.Lines.Add(new InvoiceLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                Description = itemName,
                Quantity = line.ReceivedQuantity,
                UnitPrice = line.UnitCost,
                DiscountAmount = line.DiscountAmount,
                TaxAmount = line.TaxAmount,
                LineTotal = line.LineTotal
            });
        }

        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PURCHASE_INVOICE_CREATED", nameof(Invoice), invoice.Id, invoice.InvoiceNo,
            matchStatus == MatchStatus.Mismatched
                ? $"Variance of {variance:N2} against {grn.GrnNo}"
                : $"Matched to {grn.GrnNo}", ct);

        return Result<long>.Success(invoice.Id);
    }

    public async Task<Result<long>> CreateSalesInvoiceAsync(
        CreateSalesInvoiceRequest request, CancellationToken ct = default)
    {
        var dispatch = await db.Dispatches
            .Include(d => d.Lines)
            .FirstOrDefaultAsync(d => d.Id == request.DispatchId, ct);

        if (dispatch is null) return Result<long>.Fail("NOT_FOUND", "The dispatch was not found.");

        if (!dispatch.IsPosted || dispatch.Status == DocumentStatus.Cancelled)
        {
            return Result<long>.Fail("INVALID_DOCUMENT_STATE",
                "An invoice can only be raised against a posted dispatch.");
        }

        if (await db.Invoices.AnyAsync(
                i => i.SourceTransactionType == TransactionTypeCode.Dispatch
                     && i.SourceDocumentId == dispatch.Id
                     && i.Status != DocumentStatus.Cancelled, ct))
        {
            return Result<long>.Fail("DUPLICATE",
                $"An invoice has already been raised against {dispatch.DispatchNo}.");
        }

        var customer = await db.Customers
            .Where(c => c.Id == dispatch.CustomerId)
            .Select(c => new { c.CustomerName, c.CreditDays })
            .FirstAsync(ct);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var invoice = new Invoice
        {
            InvoiceNo = await numbers.NextAsync(TransactionTypeCode.SalesInvoice, request.InvoiceDate, ct),
            InvoiceType = InvoiceType.Sales,
            InvoiceDate = request.InvoiceDate,
            DueDate = request.DueDate ?? request.InvoiceDate.AddDays(customer.CreditDays),
            PartyType = PartyType.Customer,
            PartyId = dispatch.CustomerId,
            PartyName = customer.CustomerName,
            SourceTransactionType = TransactionTypeCode.Dispatch,
            SourceDocumentId = dispatch.Id,
            SourceDocumentNo = dispatch.DispatchNo,
            SubTotal = dispatch.TotalValue,
            NetTotal = dispatch.TotalValue,
            // Nothing to match: the dispatch is the authority on what left the plant.
            MatchStatus = MatchStatus.Matched,
            Status = DocumentStatus.Completed,
            Remarks = request.Remarks
        };

        var lineNo = 1;
        foreach (var line in dispatch.Lines)
        {
            var itemName = await db.Items.Where(i => i.Id == line.ItemId)
                .Select(i => i.ItemName).FirstAsync(ct);

            invoice.Lines.Add(new InvoiceLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                Description = itemName,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineTotal = line.LineTotal
            });
        }

        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALES_INVOICE_CREATED", nameof(Invoice), invoice.Id, invoice.InvoiceNo,
            $"Raised against {dispatch.DispatchNo}", ct);

        return Result<long>.Success(invoice.Id);
    }

    /// <summary>
    /// Settles a mismatch. Accepting posts the difference so the ledger reflects what will
    /// actually be paid; rejecting leaves it open for the buyer to take up with the supplier.
    /// </summary>
    public async Task<Result> ResolveMatchAsync(
        long id, MatchInvoiceRequest request, CancellationToken ct = default)
    {
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null) return Result.Fail("NOT_FOUND", "Invoice not found.");

        if (invoice.MatchStatus != MatchStatus.Mismatched)
        {
            return Result.Fail("NOT_MISMATCHED", "This invoice does not have an outstanding variance.");
        }

        if (!request.Accept)
        {
            invoice.MatchRemarks = request.Remarks;
            invoice.MatchedBy = currentUser.UserId;
            invoice.MatchedOn = clock.UtcNow;

            await db.SaveChangesAsync(ct);
            await activity.LogAsync("INVOICE_MATCH_DISPUTED", nameof(Invoice), invoice.Id, invoice.InvoiceNo,
                request.Remarks, ct);

            return Result.Success();
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        // The receipt already credited the supplier with the GRN value, so only the difference
        // needs posting to bring the payable up to what was billed.
        if (invoice.MatchVariance != 0)
        {
            var variance = invoice.MatchVariance;

            var glResult = await gl.PostAsync(new PostingRequest(
                invoice.TransactionType, invoice.Id, invoice.InvoiceNo, invoice.InvoiceDate,
                $"Invoice variance accepted on {invoice.InvoiceNo}",
                [
                    new PostingLine(GlMappingSlot.InventoryControl,
                        variance > 0 ? variance : 0,
                        variance < 0 ? -variance : 0,
                        "Purchase price variance"),
                    new PostingLine(GlMappingSlot.AccountsPayable,
                        variance < 0 ? -variance : 0,
                        variance > 0 ? variance : 0,
                        "Purchase price variance",
                        PartyType: PartyType.Supplier, PartyId: invoice.PartyId)
                ]), ct);

            if (glResult.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
            }

            invoice.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;
            invoice.IsPosted = true;
            invoice.PostedOn = clock.UtcNow;
        }

        invoice.MatchStatus = MatchStatus.Overridden;
        invoice.MatchRemarks = request.Remarks;
        invoice.MatchedBy = currentUser.UserId;
        invoice.MatchedOn = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("INVOICE_MATCH_ACCEPTED", nameof(Invoice), invoice.Id, invoice.InvoiceNo,
            $"Variance of {invoice.MatchVariance:N2} accepted. {request.Remarks}", ct);

        return Result.Success();
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null) return Result.Fail("NOT_FOUND", "Invoice not found.");

        if (invoice.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This invoice is already cancelled.");
        }

        if (invoice.PaidAmount > 0)
        {
            return Result.Fail("ALREADY_PAID",
                "Payments have been allocated to this invoice. Unallocate them before cancelling.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (invoice.IsPosted && invoice.JournalEntryId is { } journalId)
        {
            var reversal = await gl.ReverseAsync(journalId, $"Invoice {invoice.InvoiceNo} cancelled. {reason}", ct);
            if (reversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return Result.Fail(reversal.ErrorCode!, reversal.ErrorMessage!, reversal.Details);
            }

            invoice.IsPosted = false;
        }

        invoice.Status = DocumentStatus.Cancelled;
        invoice.Remarks = $"{invoice.Remarks} Cancelled: {reason}".Trim();

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("INVOICE_CANCELLED", nameof(Invoice), invoice.Id, invoice.InvoiceNo, reason, ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<OutstandingInvoiceDto>> GetOutstandingAsync(
        int partyType, long partyId, bool isPurchase, CancellationToken ct = default)
    {
        var today = clock.Today;
        var type = isPurchase ? InvoiceType.Purchase : InvoiceType.Sales;

        return await db.Invoices
            .AsNoTracking()
            .Where(i => i.InvoiceType == type
                        && (int)i.PartyType == partyType
                        && i.PartyId == partyId
                        && i.Status != DocumentStatus.Cancelled
                        && i.PaidAmount < i.NetTotal)
            // Oldest first, which is the order money should normally be applied in.
            .OrderBy(i => i.DueDate ?? i.InvoiceDate)
            .Select(i => new OutstandingInvoiceDto(
                i.Id, i.InvoiceNo, i.InvoiceDate, i.DueDate,
                i.NetTotal, i.PaidAmount, i.NetTotal - i.PaidAmount,
                i.DueDate != null && i.DueDate < today
                    ? today.DayNumber - i.DueDate.Value.DayNumber
                    : 0))
            .ToListAsync(ct);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
