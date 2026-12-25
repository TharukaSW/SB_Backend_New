using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Reports;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Reports;

public interface IHrReportService
{
    Task<SalarySummaryDto?> GetSalarySummaryAsync(int year, int month, long? departmentId, CancellationToken ct = default);
}

public interface IDashboardService
{
    Task<DashboardDto> GetAsync(CancellationToken ct = default);
}

/// <summary>
/// Salary details summary for one period, totalled overall, by department and by employee.
/// Read from the stored salary records rather than recalculated, so the report always matches
/// the payslips that were actually issued.
/// </summary>
public sealed class HrReportService(IApplicationDbContext db) : IHrReportService
{
    public async Task<SalarySummaryDto?> GetSalarySummaryAsync(
        int year, int month, long? departmentId, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .AsNoTracking()
            .Where(p => p.Year == year && p.Month == month)
            .Select(p => new { p.Id, p.Year, p.Month, p.Status })
            .FirstOrDefaultAsync(ct);

        if (period is null) return null;

        var source = db.SalaryRecords
            .AsNoTracking()
            .Where(r => r.SalaryPeriodId == period.Id);

        if (departmentId is { } id) source = source.Where(r => r.Employee.DepartmentId == id);

        var employees = await source
            .OrderBy(r => r.Employee.EmployeeCode)
            .Select(r => new SalaryEmployeeRowDto(
                r.EmployeeId, r.Employee.EmployeeCode, r.Employee.FullName,
                r.Employee.Department != null ? r.Employee.Department.Name : null,
                r.Employee.Designation != null ? r.Employee.Designation.Name : null,
                r.DaysWorked, r.OvertimeHours,
                r.EarnedBasic, r.OvertimeAmount, r.TotalAllowances, r.GrossSalary,
                r.EpfEmployeeAmount, r.EpfEmployerAmount, r.EtfEmployerAmount,
                // Statutory deduction is reported separately, so this column is everything else.
                r.TotalDeductions - r.EpfEmployeeAmount,
                r.NetSalary, r.PaidAmount, r.NetSalary - r.PaidAmount))
            .ToListAsync(ct);

        var totals = new SalarySummaryTotalsDto(
            employees.Count,
            Round(employees.Sum(e => e.EarnedBasic)),
            Round(employees.Sum(e => e.OvertimeAmount)),
            Round(employees.Sum(e => e.Allowances)),
            Round(employees.Sum(e => e.GrossSalary)),
            Round(employees.Sum(e => e.EpfEmployee)),
            Round(employees.Sum(e => e.EpfEmployer)),
            Round(employees.Sum(e => e.EtfEmployer)),
            Round(employees.Sum(e => e.OtherDeductions)),
            Round(employees.Sum(e => e.NetSalary)),
            Round(employees.Sum(e => e.GrossSalary + e.EpfEmployer + e.EtfEmployer)),
            Round(employees.Sum(e => e.PaidAmount)),
            Round(employees.Sum(e => e.Outstanding)));

        var byDepartment = employees
            .GroupBy(e => e.DepartmentName ?? "Unassigned")
            .Select(g => new SalaryDepartmentRowDto(
                null, g.Key, g.Count(),
                Round(g.Sum(e => e.GrossSalary)),
                Round(g.Sum(e => e.NetSalary)),
                Round(g.Sum(e => e.GrossSalary + e.EpfEmployer + e.EtfEmployer))))
            .OrderByDescending(d => d.TotalEmployerCost)
            .ToList();

        return new SalarySummaryDto(
            period.Year, period.Month, $"{period.Year}-{period.Month:00}",
            period.Status.ToString(), totals, byDepartment, employees);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// The landing page: current position, this month against last, and anything that needs
/// someone's attention. Alerts are derived, not stored, so they are always current.
/// </summary>
public sealed class DashboardService(
    IApplicationDbContext db,
    IApprovalService approvals,
    IFinancialReportService financials,
    IDateTimeProvider clock) : IDashboardService
{
    public async Task<DashboardDto> GetAsync(CancellationToken ct = default)
    {
        var today = clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var stockValue = await db.StockBalances.SumAsync(b => b.TotalValue, ct);

        var lowStock = await (from item in db.Items.Where(i => i.IsStockItem && i.IsActive && i.ReorderLevel > 0)
                              join balance in db.StockBalances on item.Id equals balance.ItemId into balances
                              from balance in balances.DefaultIfEmpty()
                              where balance == null || balance.QuantityOnHand <= item.ReorderLevel
                              select item.Id).CountAsync(ct);

        var pendingApprovals = (await approvals.GetPendingForCurrentUserAsync(ct)).Count;

        var openOrders = await db.PurchaseOrders
            .Where(p => p.Status == DocumentStatus.Approved || p.Status == DocumentStatus.PartiallyReceived)
            .Select(p => new
            {
                Outstanding = p.Lines.Sum(l => (l.Quantity - l.ReceivedQuantity) * l.UnitPrice)
            })
            .ToListAsync(ct);

        var profitAndLoss = await financials.GetProfitAndLossAsync(
            new ReportPeriodRequest(monthStart, today), ct);

        var purchases = await db.Grns
            .Where(g => g.GrnDate >= monthStart && g.GrnDate <= today
                        && g.Status != DocumentStatus.Cancelled)
            .SumAsync(g => g.NetTotal, ct);

        var expenses = await db.Expenses
            .Where(e => e.ExpenseDate >= monthStart && e.ExpenseDate <= today
                        && e.Status != DocumentStatus.Cancelled)
            .SumAsync(e => e.NetTotal, ct);

        var payable = await db.Invoices
            .Where(i => i.InvoiceType == InvoiceType.Purchase && i.Status != DocumentStatus.Cancelled)
            .SumAsync(i => i.NetTotal - i.PaidAmount, ct);

        var receivable = await db.Invoices
            .Where(i => i.InvoiceType == InvoiceType.Sales && i.Status != DocumentStatus.Cancelled)
            .SumAsync(i => i.NetTotal - i.PaidAmount, ct);

        var staffTotal = await db.Employees.CountAsync(e => e.IsActive, ct);
        var presentToday = await db.AttendanceDaily
            .CountAsync(a => a.WorkDate == today && a.Status == AttendanceStatus.Present, ct);

        var trend = await BuildTrendAsync(today, ct);
        var alerts = await BuildAlertsAsync(lowStock, pendingApprovals, ct);

        return new DashboardDto(
            Round(stockValue), lowStock, pendingApprovals,
            openOrders.Count, Round(openOrders.Sum(o => o.Outstanding)),
            profitAndLoss.Revenue, Round(purchases), Round(expenses), profitAndLoss.NetProfit,
            Round(payable), Round(receivable),
            presentToday, staffTotal, trend, alerts);
    }

    /// <summary>Six months of revenue against cost of sales, for the trend chart.</summary>
    private async Task<List<DashboardTrendPointDto>> BuildTrendAsync(DateOnly today, CancellationToken ct)
    {
        var points = new List<DashboardTrendPointDto>();

        for (var offset = 5; offset >= 0; offset--)
        {
            var monthDate = new DateOnly(today.Year, today.Month, 1).AddMonths(-offset);
            var monthEnd = monthDate.AddMonths(1).AddDays(-1);

            var movements = await db.JournalEntryLines
                .AsNoTracking()
                .Where(l => l.JournalEntry.Status == JournalStatus.Posted
                            && l.JournalEntry.JournalDate >= monthDate
                            && l.JournalEntry.JournalDate <= monthEnd)
                .GroupBy(l => l.Account.AccountType)
                .Select(g => new
                {
                    AccountType = g.Key,
                    Debit = g.Sum(x => x.Debit),
                    Credit = g.Sum(x => x.Credit)
                })
                .ToListAsync(ct);

            var revenue = movements.Where(m => m.AccountType == AccountType.Revenue)
                .Sum(m => m.Credit - m.Debit);
            var cost = movements.Where(m => m.AccountType == AccountType.Expense)
                .Sum(m => m.Debit - m.Credit);

            points.Add(new DashboardTrendPointDto(
                monthDate.ToString("MMM yy"), Round(revenue), Round(cost)));
        }

        return points;
    }

    private async Task<List<DashboardAlertDto>> BuildAlertsAsync(
        int lowStock, int pendingApprovals, CancellationToken ct)
    {
        var alerts = new List<DashboardAlertDto>();

        if (lowStock > 0)
        {
            alerts.Add(new DashboardAlertDto("warning", "Low stock",
                $"{Count(lowStock, "item is", "items are")} at or below the reorder level.", "/inventory/balances"));
        }

        if (pendingApprovals > 0)
        {
            alerts.Add(new DashboardAlertDto("info", "Awaiting your approval",
                $"{Count(pendingApprovals, "document is", "documents are")} waiting on you.", "/approvals"));
        }

        // An unmapped slot means some document type will fail to post; surface it before it does.
        var unmapped = await db.GlAccountMappings.CountAsync(m => m.AccountId == null, ct);
        if (unmapped > 0)
        {
            alerts.Add(new DashboardAlertDto("error", "Incomplete general ledger mapping",
                $"{Count(unmapped, "posting slot has", "posting slots have")} no account. Documents using them cannot post.",
                "/accounting/gl-mapping"));
        }

        var overdueInvoices = await db.Invoices
            .CountAsync(i => i.Status != DocumentStatus.Cancelled
                             && i.DueDate != null
                             && i.DueDate < clock.Today
                             && i.PaidAmount < i.NetTotal, ct);

        if (overdueInvoices > 0)
        {
            alerts.Add(new DashboardAlertDto("warning", "Overdue invoices",
                $"{Count(overdueInvoices, "invoice is", "invoices are")} past the due date.", "/finance/invoices"));
        }

        return alerts;
    }

    /// <summary>"1 document is" rather than "1 documents are".</summary>
    private static string Count(int count, string singular, string plural)
        => $"{count} {(count == 1 ? singular : plural)}";

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
