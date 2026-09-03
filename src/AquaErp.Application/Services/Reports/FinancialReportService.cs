using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Reports;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Reports;

public interface IFinancialReportService
{
    Task<ProfitAndLossDto> GetProfitAndLossAsync(ReportPeriodRequest request, CancellationToken ct = default);
    Task<TrialBalanceDto> GetTrialBalanceAsync(ReportPeriodRequest request, CancellationToken ct = default);
}

/// <summary>
/// Profit and loss and trial balance, both read straight off posted journal lines.
///
/// Because every document posts its journal inside the same transaction that moves stock, these
/// figures reconcile to the operational reports by construction rather than by agreement.
/// </summary>
public sealed class FinancialReportService(IApplicationDbContext db) : IFinancialReportService
{
    public async Task<ProfitAndLossDto> GetProfitAndLossAsync(
        ReportPeriodRequest request, CancellationToken ct = default)
    {
        var current = await LoadAccountMovementsAsync(request.FromDate, request.ToDate, ct);

        // Comparative window of the same length ending the day before this one starts.
        var windowDays = request.ToDate.DayNumber - request.FromDate.DayNumber;
        var priorTo = request.FromDate.AddDays(-1);
        var priorFrom = priorTo.AddDays(-windowDays);
        var prior = await LoadAccountMovementsAsync(priorFrom, priorTo, ct);

        var revenue = BuildSection("Revenue", AccountType.Revenue, current, prior,
            a => a.AccountCode.StartsWith('4'));

        var costOfSales = BuildSection("Cost of Sales", AccountType.Expense, current, prior,
            a => a.AccountCode.StartsWith('5'));

        var operating = BuildSection("Operating Expenses", AccountType.Expense, current, prior,
            a => a.AccountCode.StartsWith('6'));

        var grossProfit = revenue.Total - costOfSales.Total;
        var netProfit = grossProfit - operating.Total;

        var comparativeGross = revenue.ComparativeTotal - costOfSales.ComparativeTotal;
        var comparativeNet = comparativeGross - operating.ComparativeTotal;

        return new ProfitAndLossDto(
            request.FromDate, request.ToDate,
            [revenue, costOfSales, operating],
            Round(revenue.Total),
            Round(costOfSales.Total),
            Round(grossProfit),
            Percent(grossProfit, revenue.Total),
            Round(operating.Total),
            Round(netProfit),
            Percent(netProfit, revenue.Total),
            Round(revenue.ComparativeTotal),
            Round(comparativeNet));
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(
        ReportPeriodRequest request, CancellationToken ct = default)
    {
        // Opening is everything posted before the window; the period columns are the window itself.
        var opening = await db.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.JournalEntry.Status == JournalStatus.Posted
                        && l.JournalEntry.JournalDate < request.FromDate)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToDictionaryAsync(x => x.AccountId, ct);

        var period = await db.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.JournalEntry.Status == JournalStatus.Posted
                        && l.JournalEntry.JournalDate >= request.FromDate
                        && l.JournalEntry.JournalDate <= request.ToDate)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToDictionaryAsync(x => x.AccountId, ct);

        var accountIds = opening.Keys.Union(period.Keys).ToList();

        var accounts = await db.ChartOfAccounts
            .AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.AccountCode, a.AccountName, a.AccountType, a.NormalBalance })
            .ToListAsync(ct);

        var rows = new List<TrialBalanceRowDto>();

        foreach (var account in accounts.OrderBy(a => a.AccountCode))
        {
            var openingMovement = opening.GetValueOrDefault(account.Id);
            var periodMovement = period.GetValueOrDefault(account.Id);

            var openingBalance = (openingMovement?.Debit ?? 0) - (openingMovement?.Credit ?? 0);
            var periodDebit = periodMovement?.Debit ?? 0;
            var periodCredit = periodMovement?.Credit ?? 0;
            var closing = openingBalance + periodDebit - periodCredit;

            // A net debit sits in the debit column and a net credit in the credit column; that
            // is what makes the two totals agree.
            rows.Add(new TrialBalanceRowDto(
                account.Id, account.AccountCode, account.AccountName,
                (int)account.AccountType, account.AccountType.ToString(),
                Round(openingBalance), Round(periodDebit), Round(periodCredit),
                closing > 0 ? Round(closing) : 0,
                closing < 0 ? Round(-closing) : 0));
        }

        var totalDebit = Round(rows.Sum(r => r.ClosingDebit));
        var totalCredit = Round(rows.Sum(r => r.ClosingCredit));

        return new TrialBalanceDto(
            request.ToDate, rows, totalDebit, totalCredit,
            // Sub-cent drift is tolerated; anything larger means something is genuinely wrong.
            IsBalanced: Math.Abs(totalDebit - totalCredit) < 0.01m);
    }

    private async Task<Dictionary<long, AccountMovement>> LoadAccountMovementsAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
        => await db.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.JournalEntry.Status == JournalStatus.Posted
                        && l.JournalEntry.JournalDate >= from
                        && l.JournalEntry.JournalDate <= to
                        && (l.Account.AccountType == AccountType.Revenue
                            || l.Account.AccountType == AccountType.Expense))
            .GroupBy(l => new { l.AccountId, l.Account.AccountCode, l.Account.AccountName, l.Account.AccountType })
            .Select(g => new AccountMovement(
                g.Key.AccountId, g.Key.AccountCode, g.Key.AccountName, g.Key.AccountType,
                g.Sum(x => x.Debit), g.Sum(x => x.Credit)))
            .ToDictionaryAsync(x => x.AccountId, ct);

    /// <summary>
    /// Builds one section. Revenue is credit less debit and expense is debit less credit, so
    /// every figure in the report reads as a positive number in its natural direction.
    /// </summary>
    private static ProfitAndLossSectionDto BuildSection(
        string title,
        AccountType accountType,
        Dictionary<long, AccountMovement> current,
        Dictionary<long, AccountMovement> prior,
        Func<AccountMovement, bool> filter)
    {
        var accountIds = current.Values.Where(a => a.AccountType == accountType).Where(filter)
            .Select(a => a.AccountId)
            .Union(prior.Values.Where(a => a.AccountType == accountType).Where(filter)
                .Select(a => a.AccountId))
            .ToList();

        var lines = new List<ProfitAndLossLineDto>();
        decimal total = 0, comparativeTotal = 0;

        foreach (var accountId in accountIds)
        {
            var movement = current.GetValueOrDefault(accountId) ?? prior[accountId];

            var amount = Signed(current.GetValueOrDefault(accountId), accountType);
            var comparative = Signed(prior.GetValueOrDefault(accountId), accountType);

            if (amount == 0 && comparative == 0) continue;

            lines.Add(new ProfitAndLossLineDto(
                movement.AccountId, movement.AccountCode, movement.AccountName,
                Round(amount), Round(comparative), 0));

            total += amount;
            comparativeTotal += comparative;
        }

        // Percentages are filled once the section total is known.
        var withPercent = lines
            .OrderByDescending(l => Math.Abs(l.Amount))
            .Select(l => l with { PercentOfSection = Percent(l.Amount, total) })
            .ToList();

        return new ProfitAndLossSectionDto(title, withPercent, Round(total), Round(comparativeTotal));
    }

    private static decimal Signed(AccountMovement? movement, AccountType type)
    {
        if (movement is null) return 0;

        return type == AccountType.Revenue
            ? movement.Credit - movement.Debit
            : movement.Debit - movement.Credit;
    }

    private static decimal Percent(decimal part, decimal whole)
        => whole == 0 ? 0 : Round(part / whole * 100m);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed record AccountMovement(
        long AccountId, string AccountCode, string AccountName, AccountType AccountType,
        decimal Debit, decimal Credit);
}
