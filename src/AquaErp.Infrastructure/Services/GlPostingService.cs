using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Enums;
using AquaErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Services;

/// <summary>
/// Creates balanced journal entries from source documents.
///
/// Three things here are deliberate responses to how the previous system failed:
/// mappings are checked by slot and reported by name, the check is callable before the user
/// commits, and posting refuses to write a half entry when anything is unresolved.
/// </summary>
public sealed class GlPostingService(
    AquaErpDbContext db,
    IDocumentNumberService numbers,
    ICurrentUser currentUser,
    IDateTimeProvider clock) : IGlPostingService
{
    /// <summary>The slots each transaction type will draw on. Used by the pre-commit check.</summary>
    private static readonly Dictionary<TransactionTypeCode, GlMappingSlot[]> RequiredSlots = new()
    {
        [TransactionTypeCode.Grn] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.AccountsPayable, GlMappingSlot.InputTax],
        [TransactionTypeCode.DirectGrn] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.AccountsPayable, GlMappingSlot.InputTax],
        [TransactionTypeCode.SupplierReturn] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.AccountsPayable, GlMappingSlot.InputTax],
        [TransactionTypeCode.DamageNote] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.DamageWriteOff],
        [TransactionTypeCode.StockAdjustment] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.StockAdjustmentGain, GlMappingSlot.StockAdjustmentLoss],
        [TransactionTypeCode.Dispatch] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.CostOfGoodsSold,
             GlMappingSlot.AccountsReceivable, GlMappingSlot.SalesRevenue, GlMappingSlot.OutputTax],
        [TransactionTypeCode.Production] =
            [GlMappingSlot.InventoryControl, GlMappingSlot.WorkInProgress, GlMappingSlot.ProductionVariance],
        [TransactionTypeCode.SalesInvoice] =
            [GlMappingSlot.AccountsReceivable, GlMappingSlot.SalesRevenue, GlMappingSlot.OutputTax],
        [TransactionTypeCode.PurchaseInvoice] =
            [GlMappingSlot.AccountsPayable, GlMappingSlot.GrnClearing, GlMappingSlot.InputTax],
        [TransactionTypeCode.Receipt] =
            [GlMappingSlot.Cash, GlMappingSlot.Bank, GlMappingSlot.AccountsReceivable],
        [TransactionTypeCode.PaymentVoucher] =
            [GlMappingSlot.Cash, GlMappingSlot.Bank, GlMappingSlot.AccountsPayable],
        [TransactionTypeCode.Expense] =
            [GlMappingSlot.GeneralExpense, GlMappingSlot.Cash, GlMappingSlot.Bank],
        [TransactionTypeCode.SalaryRun] =
            [GlMappingSlot.SalaryExpense, GlMappingSlot.OvertimeExpense, GlMappingSlot.SalaryPayable,
             GlMappingSlot.EpfEmployeePayable, GlMappingSlot.EpfEmployerExpense, GlMappingSlot.EpfEmployerPayable,
             GlMappingSlot.EtfEmployerExpense, GlMappingSlot.EtfEmployerPayable]
    };

    public async Task<GlMappingCheckResult> CheckMappingAsync(TransactionTypeCode type, CancellationToken ct = default)
    {
        if (!RequiredSlots.TryGetValue(type, out var slots))
        {
            return new GlMappingCheckResult(true, []);
        }

        var mapped = await db.GlAccountMappings
            .Where(m => slots.Contains(m.Slot) && m.AccountId != null)
            .Select(m => m.Slot)
            .ToListAsync(ct);

        var missing = slots.Except(mapped)
            .Select(s => s.ToString())
            .ToList();

        return new GlMappingCheckResult(missing.Count == 0, missing);
    }

    public async Task<long?> ResolveAccountAsync(GlMappingSlot slot, CancellationToken ct = default)
        => await db.GlAccountMappings
            .Where(m => m.Slot == slot)
            .Select(m => m.AccountId)
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> PostAsync(PostingRequest request, CancellationToken ct = default)
    {
        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(ct);
        if (company is { PostToGl: false })
        {
            // GL posting is switched off for this installation; the document still posts stock.
            return Result<long>.Success(0);
        }

        var period = await ResolvePeriodAsync(request.DocumentDate, ct);
        if (period is null)
        {
            return Result<long>.Fail("PERIOD_NOT_FOUND",
                $"No accounting period is defined for {request.DocumentDate:yyyy-MM}.");
        }

        if (period.Status != FiscalPeriodStatus.Open)
        {
            return Result<long>.Fail("PERIOD_CLOSED",
                $"Accounting period {period.Year}-{period.Month:00} is {period.Status} and cannot accept postings.");
        }

        var resolution = await ResolveLinesAsync(request.Lines, ct);
        if (resolution.Missing.Count > 0)
        {
            // Name the exact slots. The caller surfaces these so the admin knows what to map.
            return Result<long>.Fail("GL_MAPPING_MISSING",
                "The general ledger mapping is incomplete for this transaction.", resolution.Missing);
        }

        var totalDebit = Round(resolution.Lines.Sum(l => l.Debit));
        var totalCredit = Round(resolution.Lines.Sum(l => l.Credit));

        if (totalDebit != totalCredit)
        {
            var difference = totalDebit - totalCredit;
            if (Math.Abs(difference) > 0.05m)
            {
                return Result<long>.Fail("JOURNAL_UNBALANCED",
                    $"Debits of {totalDebit:N2} do not equal credits of {totalCredit:N2}.");
            }

            // Sub-cent drift from percentage tax splits goes to a rounding account rather than
            // failing the document.
            var roundingAccount = await ResolveAccountAsync(GlMappingSlot.RoundingDifference, ct);
            if (roundingAccount is null)
            {
                return Result<long>.Fail("GL_MAPPING_MISSING",
                    "A rounding difference arose but no rounding account is mapped.",
                    [nameof(GlMappingSlot.RoundingDifference)]);
            }

            resolution.Lines.Add(new ResolvedLine(
                roundingAccount.Value,
                difference < 0 ? Math.Abs(difference) : 0,
                difference > 0 ? difference : 0,
                "Rounding difference", null, null, null));

            totalDebit = Round(resolution.Lines.Sum(l => l.Debit));
            totalCredit = Round(resolution.Lines.Sum(l => l.Credit));
        }

        var journal = new JournalEntry
        {
            JournalNo = await numbers.NextAsync(TransactionTypeCode.JournalVoucher, request.DocumentDate, ct),
            JournalDate = request.DocumentDate,
            FiscalPeriodId = period.Id,
            SourceTransactionType = request.TransactionType,
            SourceDocumentId = request.DocumentId,
            SourceDocumentNo = request.DocumentNo,
            Narration = request.Narration,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            Status = JournalStatus.Posted,
            PostedOn = clock.UtcNow,
            PostedBy = currentUser.UserId,
            IsSystemGenerated = true
        };

        var lineNo = 1;
        foreach (var line in resolution.Lines.Where(l => l.Debit != 0 || l.Credit != 0))
        {
            journal.Lines.Add(new JournalEntryLine
            {
                LineNo = lineNo++,
                AccountId = line.AccountId,
                Debit = Round(line.Debit),
                Credit = Round(line.Credit),
                Description = line.Description,
                ItemId = line.ItemId,
                PartyType = line.PartyType,
                PartyId = line.PartyId
            });
        }

        db.JournalEntries.Add(journal);
        await db.SaveChangesAsync(ct);

        return Result<long>.Success(journal.Id);
    }

    public async Task<Result<long>> ReverseAsync(long journalEntryId, string reason, CancellationToken ct = default)
    {
        var original = await db.JournalEntries
            .Include(j => j.Lines)
            .FirstOrDefaultAsync(j => j.Id == journalEntryId, ct);

        if (original is null)
        {
            return Result<long>.Fail("NOT_FOUND", $"Journal entry {journalEntryId} was not found.");
        }

        if (original.Status == JournalStatus.Reversed)
        {
            return Result<long>.Fail("ALREADY_REVERSED", "This journal entry has already been reversed.");
        }

        // Reverse into today's period, not the original one, so a closed month stays closed.
        var reversalDate = clock.Today;
        var period = await ResolvePeriodAsync(reversalDate, ct);
        if (period is null || period.Status != FiscalPeriodStatus.Open)
        {
            return Result<long>.Fail("PERIOD_CLOSED",
                $"No open accounting period is available for {reversalDate:yyyy-MM} to post the reversal into.");
        }

        var reversal = new JournalEntry
        {
            JournalNo = await numbers.NextAsync(TransactionTypeCode.JournalVoucher, reversalDate, ct),
            JournalDate = reversalDate,
            FiscalPeriodId = period.Id,
            SourceTransactionType = original.SourceTransactionType,
            SourceDocumentId = original.SourceDocumentId,
            SourceDocumentNo = original.SourceDocumentNo,
            Narration = $"Reversal of {original.JournalNo}. {reason}",
            TotalDebit = original.TotalCredit,
            TotalCredit = original.TotalDebit,
            Status = JournalStatus.Posted,
            PostedOn = clock.UtcNow,
            PostedBy = currentUser.UserId,
            ReversalOfJournalId = original.Id,
            IsSystemGenerated = true
        };

        foreach (var line in original.Lines.OrderBy(l => l.LineNo))
        {
            reversal.Lines.Add(new JournalEntryLine
            {
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                // Sides swap; that is the whole of a reversal.
                Debit = line.Credit,
                Credit = line.Debit,
                Description = $"Reversal: {line.Description}",
                ItemId = line.ItemId,
                PartyType = line.PartyType,
                PartyId = line.PartyId
            });
        }

        original.Status = JournalStatus.Reversed;
        db.JournalEntries.Add(reversal);
        await db.SaveChangesAsync(ct);

        return Result<long>.Success(reversal.Id);
    }

    private async Task<FiscalPeriod?> ResolvePeriodAsync(DateOnly date, CancellationToken ct)
        => await db.FiscalPeriods
            .FirstOrDefaultAsync(p => p.Year == date.Year && p.Month == date.Month, ct);

    /// <summary>
    /// Turns slot references into account ids in one round trip, collecting every unresolved
    /// slot rather than stopping at the first, so the user fixes all of them in one pass.
    /// </summary>
    private async Task<(List<ResolvedLine> Lines, List<string> Missing)> ResolveLinesAsync(
        IReadOnlyList<PostingLine> lines, CancellationToken ct)
    {
        var slots = lines.Where(l => l.ExplicitAccountId is null).Select(l => l.Slot).Distinct().ToList();

        var map = await db.GlAccountMappings
            .Where(m => slots.Contains(m.Slot))
            .ToDictionaryAsync(m => m.Slot, m => m.AccountId, ct);

        var resolved = new List<ResolvedLine>(lines.Count);
        var missing = new List<string>();

        foreach (var line in lines)
        {
            if (line.Debit == 0 && line.Credit == 0) continue;

            long accountId;
            if (line.ExplicitAccountId is { } explicitId)
            {
                accountId = explicitId;
            }
            else if (map.TryGetValue(line.Slot, out var mapped) && mapped is { } id)
            {
                accountId = id;
            }
            else
            {
                if (!missing.Contains(line.Slot.ToString())) missing.Add(line.Slot.ToString());
                continue;
            }

            resolved.Add(new ResolvedLine(
                accountId, line.Debit, line.Credit, line.Description, line.ItemId, line.PartyType, line.PartyId));
        }

        return (resolved, missing);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed record ResolvedLine(
        long AccountId, decimal Debit, decimal Credit, string? Description,
        long? ItemId, PartyType? PartyType, long? PartyId);
}
