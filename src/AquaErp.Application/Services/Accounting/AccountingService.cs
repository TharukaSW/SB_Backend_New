using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Accounting;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Accounting;

public interface IChartOfAccountService
{
    Task<IReadOnlyList<ChartOfAccountDto>> GetTreeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ChartOfAccountDto>> GetFlatAsync(bool postableOnly, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveChartOfAccountRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveChartOfAccountRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
}

public interface IGlMappingService
{
    Task<IReadOnlyList<GlMappingDto>> GetAllAsync(CancellationToken ct = default);
    Task<Result> SaveAsync(SaveGlMappingsRequest request, CancellationToken ct = default);
    /// <summary>Readiness of every transaction type, so gaps are visible before anyone posts.</summary>
    Task<IReadOnlyList<GlReadinessDto>> GetReadinessAsync(CancellationToken ct = default);
}

public interface IFiscalPeriodService
{
    Task<IReadOnlyList<FiscalPeriodDto>> GetAsync(int year, CancellationToken ct = default);
    Task<Result> CloseAsync(long id, CancellationToken ct = default);
    Task<Result> ReopenAsync(long id, CancellationToken ct = default);
    Task<Result<int>> GenerateYearAsync(int year, CancellationToken ct = default);
}

public sealed class ChartOfAccountService(
    IApplicationDbContext db,
    IActivityLogger activity) : IChartOfAccountService
{
    public async Task<IReadOnlyList<ChartOfAccountDto>> GetTreeAsync(CancellationToken ct = default)
    {
        var accounts = await LoadWithBalancesAsync(ct);

        // Build the tree in memory rather than with recursive SQL; a chart of accounts is small
        // and this keeps the query to one round trip.
        var byParent = accounts.ToLookup(a => a.ParentId);

        List<ChartOfAccountDto> Build(long? parentId) =>
            byParent[parentId]
                .OrderBy(a => a.AccountCode)
                .Select(a => a with { Children = Build(a.Id) })
                .ToList();

        return Build(null);
    }

    public async Task<IReadOnlyList<ChartOfAccountDto>> GetFlatAsync(
        bool postableOnly, CancellationToken ct = default)
    {
        var accounts = await LoadWithBalancesAsync(ct);
        return accounts
            .Where(a => !postableOnly || (a.IsPostable && a.IsActive))
            .OrderBy(a => a.AccountCode)
            .ToList();
    }

    public async Task<Result<long>> CreateAsync(
        SaveChartOfAccountRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var level = 1;
        if (request.ParentId is { } parentId)
        {
            level = await db.ChartOfAccounts.Where(a => a.Id == parentId)
                .Select(a => a.Level).FirstAsync(ct) + 1;
        }

        var account = new ChartOfAccount
        {
            AccountCode = request.AccountCode.Trim(),
            AccountName = request.AccountName.Trim(),
            AccountType = (AccountType)request.AccountType,
            NormalBalance = (NormalBalance)request.NormalBalance,
            ParentId = request.ParentId,
            Level = level,
            IsPostable = request.IsPostable,
            IsControlAccount = request.IsControlAccount,
            IsActive = request.IsActive
        };

        db.ChartOfAccounts.Add(account);

        // A parent that has gained a child must stop accepting postings of its own, or the
        // rolled up total would double count.
        if (request.ParentId is { } id)
        {
            var parent = await db.ChartOfAccounts.FirstAsync(a => a.Id == id, ct);
            parent.IsPostable = false;
        }

        await db.SaveChangesAsync(ct);

        await activity.LogAsync("ACCOUNT_CREATED", nameof(ChartOfAccount), account.Id, account.AccountCode, ct: ct);
        return Result<long>.Success(account.Id);
    }

    public async Task<Result> UpdateAsync(
        long id, SaveChartOfAccountRequest request, CancellationToken ct = default)
    {
        var account = await db.ChartOfAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null) return Result.Fail("NOT_FOUND", "Account not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        // Changing the type after postings exist would silently reclassify history between the
        // balance sheet and the profit and loss.
        if (account.AccountType != (AccountType)request.AccountType
            && await db.JournalEntryLines.AnyAsync(l => l.AccountId == id, ct))
        {
            return Result.Fail("TYPE_LOCKED",
                "The account type cannot be changed once the account has postings.");
        }

        account.AccountCode = request.AccountCode.Trim();
        account.AccountName = request.AccountName.Trim();
        account.AccountType = (AccountType)request.AccountType;
        account.NormalBalance = (NormalBalance)request.NormalBalance;
        account.IsPostable = request.IsPostable;
        account.IsControlAccount = request.IsControlAccount;
        account.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ACCOUNT_UPDATED", nameof(ChartOfAccount), account.Id, account.AccountCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var account = await db.ChartOfAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null) return Result.Fail("NOT_FOUND", "Account not found.");

        if (await db.JournalEntryLines.AnyAsync(l => l.AccountId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This account has postings and cannot be deleted. Mark it inactive instead.");
        }

        if (await db.ChartOfAccounts.AnyAsync(a => a.ParentId == id, ct))
        {
            return Result.Fail("HAS_CHILDREN", "Delete or move the child accounts first.");
        }

        if (await db.GlAccountMappings.AnyAsync(m => m.AccountId == id, ct))
        {
            return Result.Fail("IN_USE", "This account is used by a general ledger mapping. Remap it first.");
        }

        db.ChartOfAccounts.Remove(account);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("ACCOUNT_DELETED", nameof(ChartOfAccount), id, account.AccountCode, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Reads accounts with their posted balances in one pass. The sign follows the normal
    /// balance so a liability with credits shows as a positive figure, not a negative one.
    /// </summary>
    private async Task<List<ChartOfAccountDto>> LoadWithBalancesAsync(CancellationToken ct)
    {
        var balances = await db.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.JournalEntry.Status == JournalStatus.Posted)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToDictionaryAsync(x => x.AccountId, ct);

        var accounts = await db.ChartOfAccounts
            .AsNoTracking()
            .OrderBy(a => a.AccountCode)
            .Select(a => new
            {
                a.Id, a.AccountCode, a.AccountName, a.AccountType, a.NormalBalance,
                a.ParentId, a.Level, a.IsPostable, a.IsControlAccount, a.IsActive
            })
            .ToListAsync(ct);

        return accounts.Select(a =>
        {
            var movement = balances.GetValueOrDefault(a.Id);
            var balance = movement is null
                ? 0
                : a.NormalBalance == NormalBalance.Debit
                    ? movement.Debit - movement.Credit
                    : movement.Credit - movement.Debit;

            return new ChartOfAccountDto(
                a.Id, a.AccountCode, a.AccountName,
                (int)a.AccountType, a.AccountType.ToString(),
                (int)a.NormalBalance, a.ParentId, a.Level,
                a.IsPostable, a.IsControlAccount, a.IsActive,
                Math.Round(balance, 2), []);
        }).ToList();
    }

    private async Task<Result> ValidateAsync(
        SaveChartOfAccountRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.AccountCode)) errors.Add("An account code is required.");
        if (string.IsNullOrWhiteSpace(request.AccountName)) errors.Add("An account name is required.");

        if (!Enum.IsDefined((AccountType)request.AccountType)) errors.Add("The account type is not recognised.");
        if (!Enum.IsDefined((NormalBalance)request.NormalBalance)) errors.Add("The normal balance is not recognised.");

        if (await db.ChartOfAccounts.AnyAsync(a => a.AccountCode == request.AccountCode && a.Id != existingId, ct))
        {
            errors.Add($"Account code {request.AccountCode} is already in use.");
        }

        if (request.ParentId == existingId && existingId is not null)
        {
            errors.Add("An account cannot be its own parent.");
        }

        if (request.ParentId is { } parentId
            && !await db.ChartOfAccounts.AnyAsync(a => a.Id == parentId, ct))
        {
            errors.Add("The selected parent account does not exist.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The account could not be saved.", errors);
    }
}

/// <summary>
/// The GL mapping screen.
///
/// Every slot is returned whether or not it has an account, and the readiness view names the
/// exact slots each transaction type is missing. That is the check the legacy system did not
/// have, which is why its first posting with validation enabled failed with a message that
/// named nothing.
/// </summary>
public sealed class GlMappingService(
    IApplicationDbContext db,
    IGlPostingService gl,
    IActivityLogger activity) : IGlMappingService
{
    public async Task<IReadOnlyList<GlMappingDto>> GetAllAsync(CancellationToken ct = default)
    {
        var mappings = await db.GlAccountMappings
            .AsNoTracking()
            .Select(m => new
            {
                m.Id, m.Slot, m.Description, m.AccountId,
                AccountCode = m.Account != null ? m.Account.AccountCode : null,
                AccountName = m.Account != null ? m.Account.AccountName : null
            })
            .ToListAsync(ct);

        var bySlot = mappings.ToDictionary(m => m.Slot);

        // Slots added by a later release may have no row yet, so the enum drives the list and
        // the table fills it in. The screen therefore never hides a slot that needs mapping.
        return Enum.GetValues<GlMappingSlot>()
            .Select(slot =>
            {
                var row = bySlot.GetValueOrDefault(slot);
                return new GlMappingDto(
                    row?.Id ?? 0, (int)slot, slot.ToString(), Humanise(slot),
                    row?.Description, row?.AccountId, row?.AccountCode, row?.AccountName,
                    row?.AccountId is not null);
            })
            .ToList();
    }

    public async Task<Result> SaveAsync(SaveGlMappingsRequest request, CancellationToken ct = default)
    {
        var errors = new List<string>();

        var accountIds = request.Mappings
            .Where(m => m.AccountId is not null)
            .Select(m => m.AccountId!.Value).Distinct().ToList();

        var postable = await db.ChartOfAccounts
            .Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.IsPostable, a.IsActive, a.AccountCode })
            .ToListAsync(ct);

        foreach (var missing in accountIds.Except(postable.Select(a => a.Id)))
        {
            errors.Add($"Account {missing} does not exist.");
        }

        // Mapping a slot to a group account would send postings to a node that rolls up its
        // children, double counting the total.
        foreach (var account in postable.Where(a => !a.IsPostable || !a.IsActive))
        {
            errors.Add($"Account {account.AccountCode} is not postable or is inactive and cannot be mapped.");
        }

        if (errors.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The general ledger mapping could not be saved.", errors);
        }

        var existing = await db.GlAccountMappings.ToDictionaryAsync(m => m.Slot, ct);

        foreach (var entry in request.Mappings)
        {
            if (!Enum.IsDefined((GlMappingSlot)entry.Slot)) continue;

            var slot = (GlMappingSlot)entry.Slot;

            if (existing.TryGetValue(slot, out var mapping))
            {
                mapping.AccountId = entry.AccountId;
            }
            else
            {
                db.GlAccountMappings.Add(new GlAccountMapping
                {
                    Slot = slot,
                    AccountId = entry.AccountId,
                    Description = Humanise(slot)
                });
            }
        }

        await db.SaveChangesAsync(ct);

        var mapped = request.Mappings.Count(m => m.AccountId is not null);
        await activity.LogAsync("GL_MAPPING_SAVED", nameof(GlAccountMapping), null, null,
            $"{mapped} of {request.Mappings.Count} slots mapped", ct);

        return Result.Success();
    }

    public async Task<IReadOnlyList<GlReadinessDto>> GetReadinessAsync(CancellationToken ct = default)
    {
        var results = new List<GlReadinessDto>();

        foreach (var type in Enum.GetValues<TransactionTypeCode>())
        {
            var check = await gl.CheckMappingAsync(type, ct);

            // Types with no posting rules are complete by definition; skip them so the screen
            // shows only what actually needs mapping.
            if (check.IsComplete && check.MissingSlots.Count == 0
                && type is TransactionTypeCode.PurchaseOrder or TransactionTypeCode.DirectPurchaseOrder
                    or TransactionTypeCode.SalesOrder or TransactionTypeCode.JournalVoucher)
            {
                continue;
            }

            results.Add(new GlReadinessDto(
                (int)type, type.ToString(), check.IsComplete,
                check.MissingSlots.Select(Humanise).ToList()));
        }

        return results;
    }

    private static string Humanise(GlMappingSlot slot) => Humanise(slot.ToString());

    /// <summary>Turns PascalCase slot names into readable labels for the setup screen and errors.</summary>
    private static string Humanise(string name)
    {
        var words = string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString()))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // Enum names are PascalCase, so an acronym arrives as "Grn" or "Po". Users know these as
        // GRN and PO, and that is how every printed document spells them.
        return string.Join(' ', words.Select(word => Acronyms.Contains(word) ? word.ToUpperInvariant() : word));
    }

    private static readonly HashSet<string> Acronyms =
        new(StringComparer.OrdinalIgnoreCase) { "Grn", "Po", "Gl", "Bom", "Vat", "Epf", "Etf" };
}

public sealed class FiscalPeriodService(
    IApplicationDbContext db,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IFiscalPeriodService
{
    public async Task<IReadOnlyList<FiscalPeriodDto>> GetAsync(int year, CancellationToken ct = default)
        => await db.FiscalPeriods
            .AsNoTracking()
            .Where(p => p.Year == year)
            .OrderBy(p => p.Month)
            .Select(p => new FiscalPeriodDto(
                p.Id, p.Year, p.Month, $"{p.Year}-{p.Month:00}", p.StartDate, p.EndDate,
                (int)p.Status, p.Status.ToString(), p.ClosedOn,
                db.JournalEntries.Count(j => j.FiscalPeriodId == p.Id),
                db.JournalEntries.Where(j => j.FiscalPeriodId == p.Id).Sum(j => j.TotalDebit),
                db.JournalEntries.Where(j => j.FiscalPeriodId == p.Id).Sum(j => j.TotalCredit)))
            .ToListAsync(ct);

    public async Task<Result> CloseAsync(long id, CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (period is null) return Result.Fail("NOT_FOUND", "Fiscal period not found.");

        if (period.Status != FiscalPeriodStatus.Open)
        {
            return Result.Fail("INVALID_STATE", $"This period is already {period.Status}.");
        }

        // Closing out of order would leave an earlier month open behind a published result.
        var earlierOpen = await db.FiscalPeriods
            .Where(p => (p.Year < period.Year || (p.Year == period.Year && p.Month < period.Month))
                        && p.Status == FiscalPeriodStatus.Open)
            .OrderBy(p => p.Year).ThenBy(p => p.Month)
            .Select(p => new { p.Year, p.Month })
            .FirstOrDefaultAsync(ct);

        if (earlierOpen is not null)
        {
            return Result.Fail("EARLIER_PERIOD_OPEN",
                $"Close {earlierOpen.Year}-{earlierOpen.Month:00} first; periods close in order.");
        }

        var unposted = await db.JournalEntries
            .CountAsync(j => j.FiscalPeriodId == id && j.Status == JournalStatus.Draft, ct);

        if (unposted > 0)
        {
            return Result.Fail("UNPOSTED_JOURNALS",
                $"{unposted} draft journals remain in this period. Post or delete them first.");
        }

        period.Status = FiscalPeriodStatus.Closed;
        period.ClosedOn = clock.UtcNow;
        period.ClosedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PERIOD_CLOSED", nameof(FiscalPeriod), period.Id,
            $"{period.Year}-{period.Month:00}", ct: ct);

        return Result.Success();
    }

    public async Task<Result> ReopenAsync(long id, CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (period is null) return Result.Fail("NOT_FOUND", "Fiscal period not found.");

        if (period.Status == FiscalPeriodStatus.Locked)
        {
            return Result.Fail("PERIOD_LOCKED", "A locked period cannot be reopened.");
        }

        if (period.Status == FiscalPeriodStatus.Open) return Result.Success();

        // Reopening behind a later closed month would let the published figures shift.
        var laterClosed = await db.FiscalPeriods
            .AnyAsync(p => (p.Year > period.Year || (p.Year == period.Year && p.Month > period.Month))
                           && p.Status != FiscalPeriodStatus.Open, ct);

        if (laterClosed)
        {
            return Result.Fail("LATER_PERIOD_CLOSED",
                "A later period is already closed. Reopen periods in reverse order.");
        }

        period.Status = FiscalPeriodStatus.Open;
        period.ClosedOn = null;
        period.ClosedBy = null;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("PERIOD_REOPENED", nameof(FiscalPeriod), period.Id,
            $"{period.Year}-{period.Month:00}", ct: ct);

        return Result.Success();
    }

    public async Task<Result<int>> GenerateYearAsync(int year, CancellationToken ct = default)
    {
        if (year is < 2000 or > 2100)
        {
            return Result<int>.Fail("INVALID_YEAR", "The year is outside the supported range.");
        }

        var existing = await db.FiscalPeriods
            .Where(p => p.Year == year)
            .Select(p => p.Month)
            .ToListAsync(ct);

        var toAdd = Enumerable.Range(1, 12)
            .Where(m => !existing.Contains(m))
            .Select(m => new FiscalPeriod
            {
                Year = year,
                Month = m,
                StartDate = new DateOnly(year, m, 1),
                EndDate = new DateOnly(year, m, DateTime.DaysInMonth(year, m)),
                Status = FiscalPeriodStatus.Open
            })
            .ToList();

        if (toAdd.Count == 0) return Result<int>.Success(0);

        db.FiscalPeriods.AddRange(toAdd);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("PERIODS_GENERATED", nameof(FiscalPeriod), null,
            year.ToString(), $"{toAdd.Count} periods created", ct);

        return Result<int>.Success(toAdd.Count);
    }
}
