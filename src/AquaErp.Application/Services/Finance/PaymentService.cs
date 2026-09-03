using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Finance;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Finance;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Finance;

public interface IPaymentService
{
    Task<PagedResult<PaymentListDto>> GetPagedAsync(PaymentQuery query, CancellationToken ct = default);
    Task<PaymentDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SavePaymentRequest request, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
}

public interface IExpenseService
{
    Task<PagedResult<ExpenseListDto>> GetPagedAsync(ExpenseQuery query, CancellationToken ct = default);
    Task<ExpenseDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveExpenseRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveExpenseRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
}

/// <summary>
/// Money in and out.
///
/// A payment posts and allocates in one step. Anything not applied to an invoice stays on
/// account, which is what lets a customer pay before the invoice is raised without the money
/// going missing or being force-fitted to the wrong document.
/// </summary>
public sealed class PaymentService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock) : IPaymentService
{
    public async Task<PagedResult<PaymentListDto>> GetPagedAsync(
        PaymentQuery query, CancellationToken ct = default)
    {
        var source = db.Payments.AsNoTracking();

        if (query.IsReceipt is { } isReceipt) source = source.Where(p => p.IsReceipt == isReceipt);
        if (query.PartyType is { } partyType) source = source.Where(p => (int)p.PartyType == partyType);
        if (query.PartyId is { } partyId) source = source.Where(p => p.PartyId == partyId);
        if (query.Method is { } method) source = source.Where(p => (int)p.Method == method);
        if (query.Status is { } status) source = source.Where(p => (int)p.Status == status);
        if (query.FromDate is { } from) source = source.Where(p => p.PaymentDate >= from);
        if (query.ToDate is { } to) source = source.Where(p => p.PaymentDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(p =>
                p.PaymentNo.Contains(term) ||
                p.PartyName.Contains(term) ||
                (p.ReferenceNo != null && p.ReferenceNo.Contains(term)) ||
                (p.ChequeNo != null && p.ChequeNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(p => new PaymentListDto(
                p.Id, p.PaymentNo, p.PaymentDate, p.IsReceipt, p.PartyName,
                p.Amount, p.UnallocatedAmount, (int)p.Method, p.Method.ToString(),
                p.ReferenceNo, (int)p.Status, p.Status.ToString(), p.IsPosted))
            .ToListAsync(ct);

        return PagedResult<PaymentListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<PaymentDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Payments
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PaymentDetailDto(
                p.Id, p.PaymentNo, p.PaymentDate, p.IsReceipt,
                (int)p.PartyType, p.PartyId, p.PartyName,
                p.Amount, p.UnallocatedAmount, (int)p.Method, p.Method.ToString(),
                p.BankId, p.Bank != null ? p.Bank.Name : null,
                p.ReferenceNo, p.ChequeNo, p.ChequeDate, p.Remarks,
                (int)p.Status, p.Status.ToString(), p.IsPosted, p.JournalEntryId,
                p.Allocations.Select(a => new PaymentAllocationDto(
                    a.InvoiceId, a.Invoice.InvoiceNo, a.Invoice.InvoiceDate,
                    a.Invoice.NetTotal, a.Amount)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(SavePaymentRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var partyName = await ResolvePartyNameAsync((PartyType)request.PartyType, request.PartyId, ct);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var type = request.IsReceipt
            ? TransactionTypeCode.Receipt
            : TransactionTypeCode.PaymentVoucher;

        var allocated = request.Allocations.Sum(a => a.Amount);

        var payment = new Payment
        {
            PaymentNo = await numbers.NextAsync(type, request.PaymentDate, ct),
            PaymentDate = request.PaymentDate,
            IsReceipt = request.IsReceipt,
            PartyType = (PartyType)request.PartyType,
            PartyId = request.PartyId,
            PartyName = partyName,
            Amount = request.Amount,
            UnallocatedAmount = Round(request.Amount - allocated),
            Method = (PaymentMethod)request.Method,
            BankId = request.BankId,
            ReferenceNo = request.ReferenceNo,
            ChequeNo = request.ChequeNo,
            ChequeDate = request.ChequeDate,
            Remarks = request.Remarks,
            Status = DocumentStatus.Completed
        };

        foreach (var allocation in request.Allocations.Where(a => a.Amount > 0))
        {
            payment.Allocations.Add(new PaymentAllocation
            {
                InvoiceId = allocation.InvoiceId,
                Amount = allocation.Amount
            });
        }

        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);

        await ApplyAllocationsAsync(payment, reverse: false, ct);

        var glResult = await gl.PostAsync(BuildPosting(payment, request.BankId), ct);
        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result<long>.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        payment.IsPosted = true;
        payment.PostedOn = clock.UtcNow;
        payment.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync(
            request.IsReceipt ? "RECEIPT_CREATED" : "PAYMENT_CREATED",
            nameof(Payment), payment.Id, payment.PaymentNo,
            $"{payment.Amount:N2} from {partyName}, {allocated:N2} allocated", ct);

        return Result<long>.Success(payment.Id);
    }

    public async Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default)
    {
        var payment = await db.Payments
            .Include(p => p.Allocations)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (payment is null) return Result.Fail("NOT_FOUND", "Payment not found.");

        if (payment.Status == DocumentStatus.Cancelled)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "This payment is already cancelled.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        // Give the invoices their outstanding balance back before the payment disappears.
        await ApplyAllocationsAsync(payment, reverse: true, ct);

        if (payment.IsPosted && payment.JournalEntryId is { } journalId)
        {
            var reversal = await gl.ReverseAsync(journalId, $"Payment {payment.PaymentNo} cancelled. {reason}", ct);
            if (reversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return Result.Fail(reversal.ErrorCode!, reversal.ErrorMessage!, reversal.Details);
            }

            payment.IsPosted = false;
        }

        payment.Status = DocumentStatus.Cancelled;
        payment.Remarks = $"{payment.Remarks} Cancelled: {reason}".Trim();

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("PAYMENT_CANCELLED", nameof(Payment), payment.Id, payment.PaymentNo, reason, ct);
        return Result.Success();
    }

    /// <summary>
    /// A receipt debits cash or bank and clears the receivable. A payment does the mirror image.
    /// Money on account still moves through the party control account, so the subsidiary ledger
    /// and the balance sheet agree even before the money is applied to a document.
    /// </summary>
    private static PostingRequest BuildPosting(Payment payment, long? bankId)
    {
        // Cheque and transfer settle through the bank; cash through the till.
        var settlementSlot = payment.Method is PaymentMethod.Cash
            ? GlMappingSlot.Cash
            : GlMappingSlot.Bank;

        var partySlot = payment.IsReceipt
            ? GlMappingSlot.AccountsReceivable
            : GlMappingSlot.AccountsPayable;

        var lines = payment.IsReceipt
            ?
            [
                new PostingLine(settlementSlot, payment.Amount, 0, $"Receipt {payment.PaymentNo}"),
                new PostingLine(partySlot, 0, payment.Amount, $"Receipt {payment.PaymentNo}",
                    PartyType: payment.PartyType, PartyId: payment.PartyId)
            ]
            : new List<PostingLine>
            {
                new(partySlot, payment.Amount, 0, $"Payment {payment.PaymentNo}",
                    PartyType: payment.PartyType, PartyId: payment.PartyId),
                new(settlementSlot, 0, payment.Amount, $"Payment {payment.PaymentNo}")
            };

        return new PostingRequest(
            payment.TransactionType, payment.Id, payment.PaymentNo, payment.PaymentDate,
            payment.IsReceipt
                ? $"Received from {payment.PartyName}"
                : $"Paid to {payment.PartyName}",
            lines);
    }

    private async Task ApplyAllocationsAsync(Payment payment, bool reverse, CancellationToken ct)
    {
        if (payment.Allocations.Count == 0) return;

        var invoiceIds = payment.Allocations.Select(a => a.InvoiceId).ToList();

        var invoices = await db.Invoices
            .Where(i => invoiceIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, ct);

        foreach (var allocation in payment.Allocations)
        {
            if (!invoices.TryGetValue(allocation.InvoiceId, out var invoice)) continue;

            invoice.PaidAmount = reverse
                ? Math.Max(0, invoice.PaidAmount - allocation.Amount)
                : invoice.PaidAmount + allocation.Amount;
        }
    }

    private async Task<Result> ValidateAsync(SavePaymentRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Amount <= 0) errors.Add("The payment amount must be above zero.");
        if (!Enum.IsDefined((PaymentMethod)request.Method)) errors.Add("The payment method is not recognised.");
        if (!Enum.IsDefined((PartyType)request.PartyType)) errors.Add("The party type is not recognised.");

        if (request.Allocations.Any(a => a.Amount <= 0))
            errors.Add("An allocation amount must be above zero.");

        var allocated = request.Allocations.Sum(a => a.Amount);
        if (allocated > request.Amount)
        {
            errors.Add($"Allocations of {allocated:N2} exceed the payment amount of {request.Amount:N2}.");
        }

        var duplicates = request.Allocations
            .GroupBy(a => a.InvoiceId)
            .Where(g => g.Count() > 1)
            .ToList();

        if (duplicates.Count > 0) errors.Add("The same invoice has been allocated more than once.");

        // Cheque details are the only record of an instrument that has not cleared yet.
        if ((PaymentMethod)request.Method == PaymentMethod.Cheque && string.IsNullOrWhiteSpace(request.ChequeNo))
        {
            errors.Add("A cheque number is required for a cheque payment.");
        }

        if (request.Allocations.Count > 0)
        {
            var invoiceIds = request.Allocations.Select(a => a.InvoiceId).Distinct().ToList();

            var invoices = await db.Invoices
                .Where(i => invoiceIds.Contains(i.Id))
                .Select(i => new
                {
                    i.Id, i.InvoiceNo, i.NetTotal, i.PaidAmount, i.Status, i.PartyId, i.InvoiceType
                })
                .ToDictionaryAsync(i => i.Id, ct);

            foreach (var allocation in request.Allocations)
            {
                if (!invoices.TryGetValue(allocation.InvoiceId, out var invoice))
                {
                    errors.Add($"Invoice {allocation.InvoiceId} does not exist.");
                    continue;
                }

                if (invoice.Status == DocumentStatus.Cancelled)
                {
                    errors.Add($"Invoice {invoice.InvoiceNo} is cancelled and cannot be settled.");
                    continue;
                }

                if (invoice.PartyId != request.PartyId)
                {
                    errors.Add($"Invoice {invoice.InvoiceNo} belongs to a different party.");
                    continue;
                }

                // A receipt settles a sales invoice; a payment settles a purchase invoice.
                var expected = request.IsReceipt ? InvoiceType.Sales : InvoiceType.Purchase;
                if (invoice.InvoiceType != expected)
                {
                    errors.Add($"Invoice {invoice.InvoiceNo} is a {invoice.InvoiceType} invoice and cannot be settled this way.");
                    continue;
                }

                var outstanding = invoice.NetTotal - invoice.PaidAmount;
                if (allocation.Amount > outstanding)
                {
                    errors.Add(
                        $"Allocating {allocation.Amount:N2} to {invoice.InvoiceNo} exceeds its outstanding {outstanding:N2}.");
                }
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The payment could not be saved.", errors);
    }

    private async Task<string> ResolvePartyNameAsync(PartyType partyType, long partyId, CancellationToken ct)
        => partyType switch
        {
            PartyType.Supplier => await db.Suppliers.Where(s => s.Id == partyId)
                .Select(s => s.SupplierName).FirstOrDefaultAsync(ct) ?? "Unknown supplier",
            PartyType.Customer => await db.Customers.Where(c => c.Id == partyId)
                .Select(c => c.CustomerName).FirstOrDefaultAsync(ct) ?? "Unknown customer",
            PartyType.Employee => await db.Employees.Where(e => e.Id == partyId)
                .Select(e => e.FullName).FirstOrDefaultAsync(ct) ?? "Unknown employee",
            _ => "Other"
        };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
