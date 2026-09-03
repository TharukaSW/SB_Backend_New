using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Accounting;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Accounting;

public interface IJournalService
{
    Task<PagedResult<JournalEntryListDto>> GetPagedAsync(JournalQuery query, CancellationToken ct = default);
    Task<JournalEntryDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    /// <summary>Manual journal voucher. System journals are written by their source document instead.</summary>
    Task<Result<long>> CreateAsync(SaveJournalEntryRequest request, CancellationToken ct = default);
    Task<Result> ReverseAsync(long id, string reason, CancellationToken ct = default);
}

/// <summary>
/// Reading the ledger, and raising manual journal vouchers for the corrections that no document
/// covers. System generated journals are read only here; correcting one means reversing it or
/// cancelling the document that produced it, so the ledger and the documents never diverge.
/// </summary>
public sealed class JournalService(
    IApplicationDbContext db,
    IGlPostingService gl,
    IDocumentNumberService numbers,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IJournalService
{
    public async Task<PagedResult<JournalEntryListDto>> GetPagedAsync(
        JournalQuery query, CancellationToken ct = default)
    {
        var source = db.JournalEntries.AsNoTracking();

        if (query.FromDate is { } from) source = source.Where(j => j.JournalDate >= from);
        if (query.ToDate is { } to) source = source.Where(j => j.JournalDate <= to);
        if (query.Status is { } status) source = source.Where(j => (int)j.Status == status);
        if (query.ManualOnly == true) source = source.Where(j => !j.IsSystemGenerated);

        if (query.SourceTransactionType is { } sourceType)
        {
            source = source.Where(j => j.SourceTransactionType != null
                                       && (int)j.SourceTransactionType == sourceType);
        }

        if (query.AccountId is { } accountId)
        {
            source = source.Where(j => j.Lines.Any(l => l.AccountId == accountId));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(j =>
                j.JournalNo.Contains(term) ||
                (j.SourceDocumentNo != null && j.SourceDocumentNo.Contains(term)) ||
                (j.Narration != null && j.Narration.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(j => j.JournalDate).ThenByDescending(j => j.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(j => new JournalEntryListDto(
                j.Id, j.JournalNo, j.JournalDate,
                j.SourceTransactionType == null ? null : (int)j.SourceTransactionType,
                j.SourceTransactionType == null ? null : j.SourceTransactionType.ToString(),
                j.SourceDocumentNo, j.Narration,
                j.TotalDebit, j.TotalCredit, (int)j.Status, j.Status.ToString(), j.IsSystemGenerated))
            .ToListAsync(ct);

        return PagedResult<JournalEntryListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<JournalEntryDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.JournalEntries
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => new JournalEntryDetailDto(
                j.Id, j.JournalNo, j.JournalDate, j.FiscalPeriodId,
                $"{j.FiscalPeriod.Year}-{j.FiscalPeriod.Month:00}",
                j.SourceTransactionType == null ? null : (int)j.SourceTransactionType,
                j.SourceTransactionType == null ? null : j.SourceTransactionType.ToString(),
                j.SourceDocumentId, j.SourceDocumentNo, j.Narration,
                j.TotalDebit, j.TotalCredit, (int)j.Status, j.Status.ToString(),
                j.PostedOn, j.ReversalOfJournalId, j.IsSystemGenerated,
                j.Lines.OrderBy(l => l.LineNo).Select(l => new JournalEntryLineDto(
                    l.Id, l.LineNo, l.AccountId, l.Account.AccountCode, l.Account.AccountName,
                    l.Debit, l.Credit, l.Description, l.ItemId, null)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(
        SaveJournalEntryRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var period = await db.FiscalPeriods
            .FirstOrDefaultAsync(p => p.Year == request.JournalDate.Year
                                      && p.Month == request.JournalDate.Month, ct);

        if (period is null)
        {
            return Result<long>.Fail("PERIOD_NOT_FOUND",
                $"No accounting period is defined for {request.JournalDate:yyyy-MM}.");
        }

        if (period.Status != FiscalPeriodStatus.Open)
        {
            return Result<long>.Fail("PERIOD_CLOSED",
                $"Accounting period {period.Year}-{period.Month:00} is {period.Status} and cannot accept postings.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        var journal = new JournalEntry
        {
            JournalNo = await numbers.NextAsync(TransactionTypeCode.JournalVoucher, request.JournalDate, ct),
            JournalDate = request.JournalDate,
            FiscalPeriodId = period.Id,
            Narration = request.Narration,
            TotalDebit = Round(request.Lines.Sum(l => l.Debit)),
            TotalCredit = Round(request.Lines.Sum(l => l.Credit)),
            Status = JournalStatus.Posted,
            PostedOn = clock.UtcNow,
            PostedBy = currentUser.UserId,
            IsSystemGenerated = false
        };

        var lineNo = 1;
        foreach (var line in request.Lines.Where(l => l.Debit != 0 || l.Credit != 0))
        {
            journal.Lines.Add(new JournalEntryLine
            {
                LineNo = lineNo++,
                AccountId = line.AccountId,
                Debit = Round(line.Debit),
                Credit = Round(line.Credit),
                Description = line.Description
            });
        }

        db.JournalEntries.Add(journal);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("JOURNAL_CREATED", nameof(JournalEntry), journal.Id, journal.JournalNo,
            $"Debit {journal.TotalDebit:N2}, credit {journal.TotalCredit:N2}", ct);

        return Result<long>.Success(journal.Id);
    }

    public async Task<Result> ReverseAsync(long id, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Fail("REASON_REQUIRED", "A reason is required when reversing a journal.");
        }

        var journal = await db.JournalEntries
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => new { j.Id, j.JournalNo, j.Status, j.SourceTransactionType })
            .FirstOrDefaultAsync(ct);

        if (journal is null) return Result.Fail("NOT_FOUND", "Journal entry not found.");

        // Reversing a document's journal on its own would leave the document claiming to be
        // posted; the document must be cancelled instead, which reverses both together.
        if (journal.SourceTransactionType is not null)
        {
            return Result.Fail("SYSTEM_JOURNAL",
                "This journal belongs to a source document. Cancel that document instead, which reverses stock and ledger together.");
        }

        var result = await gl.ReverseAsync(id, reason, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!, result.Details);

        await activity.LogAsync("JOURNAL_REVERSED", nameof(JournalEntry), id, journal.JournalNo, reason, ct);
        return Result.Success();
    }

    private async Task<Result> ValidateAsync(SaveJournalEntryRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        var lines = request.Lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList();

        if (lines.Count < 2) errors.Add("A journal needs at least two lines.");

        if (lines.Any(l => l.Debit < 0 || l.Credit < 0))
            errors.Add("Debit and credit amounts cannot be negative.");

        if (lines.Any(l => l.Debit > 0 && l.Credit > 0))
            errors.Add("A line can carry a debit or a credit, not both.");

        var totalDebit = Round(lines.Sum(l => l.Debit));
        var totalCredit = Round(lines.Sum(l => l.Credit));

        if (totalDebit != totalCredit)
        {
            errors.Add($"Debits of {totalDebit:N2} do not equal credits of {totalCredit:N2}.");
        }

        if (totalDebit == 0) errors.Add("A journal cannot be for a zero amount.");

        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();

        var accounts = await db.ChartOfAccounts
            .Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.AccountCode, a.IsPostable, a.IsActive, a.IsControlAccount })
            .ToListAsync(ct);

        foreach (var missing in accountIds.Except(accounts.Select(a => a.Id)))
        {
            errors.Add($"Account {missing} does not exist.");
        }

        foreach (var account in accounts.Where(a => !a.IsPostable || !a.IsActive))
        {
            errors.Add($"Account {account.AccountCode} is a group or inactive account and cannot be posted to.");
        }

        // Control accounts are maintained by the documents that own them; a manual entry here
        // would put the subsidiary ledger out of step with the general ledger.
        foreach (var account in accounts.Where(a => a.IsControlAccount))
        {
            errors.Add(
                $"Account {account.AccountCode} is a control account maintained by the system and cannot take a manual journal.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The journal could not be saved.", errors);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
