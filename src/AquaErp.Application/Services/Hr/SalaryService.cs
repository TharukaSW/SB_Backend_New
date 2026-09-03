using System.Linq.Expressions;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Hr;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Hr;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Hr;

public interface ISalaryService
{
    Task<IReadOnlyList<SalaryPeriodDto>> GetPeriodsAsync(int? year, CancellationToken ct = default);
    Task<SalaryPeriodDto?> GetPeriodAsync(int year, int month, CancellationToken ct = default);
    Task<IReadOnlyList<SalaryRecordDto>> GetRecordsAsync(long periodId, CancellationToken ct = default);
    Task<SalaryRecordDto?> GetRecordAsync(long recordId, CancellationToken ct = default);
    Task<Result<SalaryPeriodDto>> CalculateAsync(CalculateSalaryRequest request, CancellationToken ct = default);
    Task<Result> AdjustRecordAsync(long recordId, AdjustSalaryRecordRequest request, CancellationToken ct = default);
    Task<Result> SubmitAsync(long periodId, CancellationToken ct = default);
    Task<Result> ApproveAsync(long periodId, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long periodId, string remarks, CancellationToken ct = default);
    Task<Result> ReopenAsync(long periodId, string reason, CancellationToken ct = default);
    Task<Result> CloseAsync(long periodId, CancellationToken ct = default);
    Task<Result<int>> PayBatchAsync(long periodId, PaySalaryBatchRequest request, CancellationToken ct = default);
    Task<Result> PayRecordAsync(long recordId, SalaryPaymentRequest request, CancellationToken ct = default);
    StatutoryRatesDto GetStatutoryRates();
}

/// <summary>
/// Monthly payroll.
///
/// Every figure is written onto the salary record rather than derived at read time, so a
/// payslip reprinted next year still shows what was actually paid even after rates, allowances
/// or the employee master have changed. Approving the run posts one journal for the whole
/// month and locks the attendance it was calculated from.
///
/// Statutory rates follow Sri Lankan practice: the employee contributes eight percent to EPF,
/// the employer twelve, and the employer a further three to ETF. EPF is charged on basic plus
/// the allowances flagged as liable, not on gross, because overtime and non liable allowances
/// sit outside the contribution base.
/// </summary>
public sealed class SalaryService(
    IApplicationDbContext db,
    IApprovalService approvals,
    IGlPostingService gl,
    IDocumentNumberService numbers,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : ISalaryService
{
    private const decimal EpfEmployeeRate = 8m;
    private const decimal EpfEmployerRate = 12m;
    private const decimal EtfEmployerRate = 3m;
    private const TransactionTypeCode Type = TransactionTypeCode.SalaryRun;

    public StatutoryRatesDto GetStatutoryRates() => new(EpfEmployeeRate, EpfEmployerRate, EtfEmployerRate);

    public async Task<IReadOnlyList<SalaryPeriodDto>> GetPeriodsAsync(int? year, CancellationToken ct = default)
    {
        var source = db.SalaryPeriods.AsNoTracking();
        if (year is { } y) source = source.Where(p => p.Year == y);

        return await source
            .OrderByDescending(p => p.Year).ThenByDescending(p => p.Month)
            .Select(ProjectPeriod)
            .ToListAsync(ct);
    }

    public async Task<SalaryPeriodDto?> GetPeriodAsync(int year, int month, CancellationToken ct = default)
        => await db.SalaryPeriods
            .AsNoTracking()
            .Where(p => p.Year == year && p.Month == month)
            .Select(ProjectPeriod)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<SalaryRecordDto>> GetRecordsAsync(long periodId, CancellationToken ct = default)
        => await db.SalaryRecords
            .AsNoTracking()
            .Where(r => r.SalaryPeriodId == periodId)
            .OrderBy(r => r.Employee.EmployeeCode)
            .Select(ProjectRecord)
            .ToListAsync(ct);

    public async Task<SalaryRecordDto?> GetRecordAsync(long recordId, CancellationToken ct = default)
        => await db.SalaryRecords
            .AsNoTracking()
            .Where(r => r.Id == recordId)
            .Select(ProjectRecord)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Builds or rebuilds the month. Recalculating replaces the records outright, which is why
    /// it is blocked once the run has been approved.
    /// </summary>
    public async Task<Result<SalaryPeriodDto>> CalculateAsync(
        CalculateSalaryRequest request, CancellationToken ct = default)
    {
        if (request.Month is < 1 or > 12)
        {
            return Result<SalaryPeriodDto>.Fail("INVALID_MONTH", "The month must be between 1 and 12.");
        }

        var startDate = new DateOnly(request.Year, request.Month, 1);
        var endDate = new DateOnly(request.Year, request.Month,
            DateTime.DaysInMonth(request.Year, request.Month));

        if (startDate > clock.Today)
        {
            return Result<SalaryPeriodDto>.Fail("FUTURE_PERIOD", "Salary cannot be calculated for a future month.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        var period = await db.SalaryPeriods
            .Include(p => p.Records).ThenInclude(r => r.Components)
            .FirstOrDefaultAsync(p => p.Year == request.Year && p.Month == request.Month, ct);

        if (period is null)
        {
            period = new SalaryPeriod
            {
                Year = request.Year,
                Month = request.Month,
                StartDate = startDate,
                EndDate = endDate,
                Status = DocumentStatus.Draft
            };
            db.SalaryPeriods.Add(period);
        }
        else if (period.Status is DocumentStatus.Approved or DocumentStatus.Closed)
        {
            return Result<SalaryPeriodDto>.Fail("PERIOD_LOCKED",
                $"Salary for {request.Year}-{request.Month:00} is {period.Status} and cannot be recalculated. Reopen it first.");
        }

        var employees = await LoadEmployeesAsync(request.EmployeeIds, endDate, ct);
        if (employees.Count == 0)
        {
            return Result<SalaryPeriodDto>.Fail("NO_EMPLOYEES", "No active employees were found for this period.");
        }

        var workingDays = await CountWorkingDaysAsync(startDate, endDate, ct);
        var attendance = await LoadAttendanceAsync(employees.Select(e => e.Id).ToList(), startDate, endDate, ct);

        // Recalculating a specific set leaves other employees alone; recalculating the whole
        // payroll replaces everything.
        var scope = request.EmployeeIds is { Count: > 0 }
            ? period.Records.Where(r => request.EmployeeIds.Contains(r.EmployeeId)).ToList()
            : period.Records.ToList();

        foreach (var existing in scope)
        {
            db.SalaryRecordComponents.RemoveRange(existing.Components);
            db.SalaryRecords.Remove(existing);
            period.Records.Remove(existing);
        }

        foreach (var employee in employees)
        {
            var days = attendance.GetValueOrDefault(employee.Id) ?? new AttendanceTotals();
            period.Records.Add(BuildRecord(employee, days, workingDays));
        }

        period.Status = DocumentStatus.Draft;
        period.CalculatedOn = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALARY_CALCULATED", nameof(SalaryPeriod), period.Id,
            $"{request.Year}-{request.Month:00}", $"{employees.Count} employees", ct);

        return Result<SalaryPeriodDto>.Success((await GetPeriodAsync(request.Year, request.Month, ct))!);
    }

    /// <summary>
    /// Calculates one payslip.
    ///
    /// Monthly staff are prorated on days actually worked against the working days in the
    /// month; daily staff are simply rate multiplied by days. Allowances and deductions come
    /// from the employee assignment and are snapshotted onto the record.
    /// </summary>
    private SalaryRecord BuildRecord(EmployeeSnapshot employee, AttendanceTotals attendance, int workingDays)
    {
        var record = new SalaryRecord
        {
            EmployeeId = employee.Id,
            WorkingDays = workingDays,
            DaysWorked = attendance.PresentDays,
            DaysAbsent = attendance.AbsentDays,
            LeaveDays = attendance.LeaveDays,
            SalaryType = employee.SalaryType,
            BasicSalary = employee.BasicSalary,
            OvertimeHours = attendance.OvertimeHours,
            OvertimeRate = employee.OvertimeRate
        };

        // A half day counts as half a day worked for pay purposes.
        var paidDays = attendance.PresentDays + attendance.LeaveDays + attendance.HolidayDays
                       + attendance.HalfDays / 2m;

        record.EarnedBasic = employee.SalaryType switch
        {
            SalaryType.Daily => Round(employee.DailyRate * paidDays),
            SalaryType.Hourly => Round(employee.HourlyRate * attendance.WorkedHours),
            // Guard the divide so a month with no configured working days does not blow up.
            _ => workingDays <= 0
                ? Round(employee.BasicSalary)
                : Round(employee.BasicSalary * Math.Min(paidDays, workingDays) / workingDays)
        };

        record.OvertimeAmount = Round(employee.OvertimeRate * attendance.OvertimeHours);

        decimal allowances = 0, deductions = 0, epfLiableAllowances = 0;

        foreach (var component in employee.Components)
        {
            var amount = component.CalculationType switch
            {
                SalaryCalculationType.PercentageOfBasic => Round(record.EarnedBasic * component.Value / 100m),
                SalaryCalculationType.PercentageOfGross =>
                    Round((record.EarnedBasic + record.OvertimeAmount) * component.Value / 100m),
                _ => Round(component.Value)
            };

            if (amount == 0) continue;

            record.Components.Add(new SalaryRecordComponent
            {
                SalaryComponentId = component.Id,
                ComponentName = component.Name,
                ComponentType = component.ComponentType,
                Amount = amount,
                IsEpfLiable = component.IsEpfLiable
            });

            if (component.ComponentType == SalaryComponentType.Allowance)
            {
                if (component.AffectsGross) allowances += amount;
                if (component.IsEpfLiable) epfLiableAllowances += amount;
            }
            else
            {
                deductions += amount;
            }
        }

        record.TotalAllowances = Round(allowances);
        record.GrossSalary = Round(record.EarnedBasic + record.OvertimeAmount + allowances);

        // EPF is charged on basic plus liable allowances only, not on overtime.
        record.EpfBase = Round(record.EarnedBasic + epfLiableAllowances);

        record.EpfEmployeeRate = employee.IsEpfEligible ? EpfEmployeeRate : 0;
        record.EpfEmployerRate = employee.IsEpfEligible ? EpfEmployerRate : 0;
        record.EtfEmployerRate = employee.IsEtfEligible ? EtfEmployerRate : 0;

        record.EpfEmployeeAmount = Round(record.EpfBase * record.EpfEmployeeRate / 100m);
        record.EpfEmployerAmount = Round(record.EpfBase * record.EpfEmployerRate / 100m);
        record.EtfEmployerAmount = Round(record.EpfBase * record.EtfEmployerRate / 100m);

        record.TotalDeductions = Round(deductions + record.EpfEmployeeAmount);
        record.NetSalary = Round(record.GrossSalary - record.TotalDeductions);
        record.EmployerCost = Round(record.GrossSalary + record.EpfEmployerAmount + record.EtfEmployerAmount);

        return record;
    }

    /// <summary>Manual correction to one payslip before the run is approved.</summary>
    public async Task<Result> AdjustRecordAsync(
        long recordId, AdjustSalaryRecordRequest request, CancellationToken ct = default)
    {
        var record = await db.SalaryRecords
            .Include(r => r.Components)
            .Include(r => r.SalaryPeriod)
            .FirstOrDefaultAsync(r => r.Id == recordId, ct);

        if (record is null) return Result.Fail("NOT_FOUND", "Salary record not found.");

        if (record.SalaryPeriod.Status is DocumentStatus.Approved or DocumentStatus.Closed)
        {
            return Result.Fail("PERIOD_LOCKED",
                $"This salary period is {record.SalaryPeriod.Status} and can no longer be adjusted.");
        }

        if (request.OvertimeHours < 0) return Result.Fail("INVALID_OVERTIME", "Overtime hours cannot be negative.");
        if (request.Components.Any(c => c.Amount < 0))
            return Result.Fail("INVALID_AMOUNT", "A component amount cannot be negative.");

        var componentIds = request.Components.Select(c => c.SalaryComponentId).Distinct().ToList();
        var definitions = await db.SalaryComponents
            .Where(c => componentIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var unknown = componentIds.Except(definitions.Keys).ToList();
        if (unknown.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "One or more salary components do not exist.",
                unknown.Select(id => $"Salary component {id} does not exist.").ToList());
        }

        record.OvertimeHours = request.OvertimeHours;
        record.OvertimeAmount = Round(record.OvertimeRate * request.OvertimeHours);
        record.Remarks = request.Remarks;

        db.SalaryRecordComponents.RemoveRange(record.Components);
        record.Components.Clear();

        decimal allowances = 0, deductions = 0, epfLiableAllowances = 0;

        foreach (var entry in request.Components.Where(e => e.Amount != 0))
        {
            var definition = definitions[entry.SalaryComponentId];

            record.Components.Add(new SalaryRecordComponent
            {
                SalaryComponentId = definition.Id,
                ComponentName = definition.Name,
                ComponentType = definition.ComponentType,
                Amount = Round(entry.Amount),
                IsEpfLiable = definition.IsEpfLiable
            });

            if (definition.ComponentType == SalaryComponentType.Allowance)
            {
                if (definition.AffectsGross) allowances += entry.Amount;
                if (definition.IsEpfLiable) epfLiableAllowances += entry.Amount;
            }
            else
            {
                deductions += entry.Amount;
            }
        }

        record.TotalAllowances = Round(allowances);
        record.GrossSalary = Round(record.EarnedBasic + record.OvertimeAmount + allowances);
        record.EpfBase = Round(record.EarnedBasic + epfLiableAllowances);
        record.EpfEmployeeAmount = Round(record.EpfBase * record.EpfEmployeeRate / 100m);
        record.EpfEmployerAmount = Round(record.EpfBase * record.EpfEmployerRate / 100m);
        record.EtfEmployerAmount = Round(record.EpfBase * record.EtfEmployerRate / 100m);
        record.TotalDeductions = Round(deductions + record.EpfEmployeeAmount);
        record.NetSalary = Round(record.GrossSalary - record.TotalDeductions);
        record.EmployerCost = Round(record.GrossSalary + record.EpfEmployerAmount + record.EtfEmployerAmount);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALARY_RECORD_ADJUSTED", nameof(SalaryRecord), record.Id,
            null, $"Net {record.NetSalary:N2}. {request.Remarks}", ct);

        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long periodId, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .Include(p => p.Records)
            .FirstOrDefaultAsync(p => p.Id == periodId, ct);

        if (period is null) return Result.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected salary run can be submitted. This one is {period.Status}.");
        }

        if (period.Records.Count == 0)
        {
            return Result.Fail("NOT_CALCULATED", "Calculate the salary run before submitting it.");
        }

        var mapping = await gl.CheckMappingAsync(Type, ct);
        if (!mapping.IsComplete && await db.Companies.Select(c => c.BlockOnMissingGlMapping).FirstOrDefaultAsync(ct))
        {
            return Result.Fail("GL_MAPPING_MISSING",
                "This salary run cannot be submitted until the general ledger mapping is complete.",
                mapping.MissingSlots);
        }

        var total = period.Records.Sum(r => r.EmployerCost);
        var documentNo = $"SAL-{period.Year}-{period.Month:00}";

        var initiated = await approvals.InitiateAsync(Type, period.Id, documentNo, total, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        if (initiated.Value > 0)
        {
            period.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            await activity.LogAsync("SALARY_SUBMITTED", nameof(SalaryPeriod), period.Id, documentNo, ct: ct);
            return Result.Success();
        }

        return await PostAsync(period, ct);
    }

    public async Task<Result> ApproveAsync(long periodId, string? remarks, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .Include(p => p.Records)
            .FirstOrDefaultAsync(p => p.Id == periodId, ct);

        if (period is null) return Result.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a salary run awaiting approval can be approved. This one is {period.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, period.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value)
        {
            await activity.LogAsync("SALARY_LEVEL_APPROVED", nameof(SalaryPeriod), period.Id, null, remarks, ct);
            return Result.Success();
        }

        return await PostAsync(period, ct);
    }

    public async Task<Result> RejectAsync(long periodId, string remarks, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct);
        if (period is null) return Result.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only a salary run awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, period.Id, remarks, ct);
        if (result.IsFailure) return result;

        period.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALARY_REJECTED", nameof(SalaryPeriod), period.Id, null, remarks, ct);
        return Result.Success();
    }

    /// <summary>
    /// Reverses the payroll journal and returns the run to draft. Blocked once any payment has
    /// been made, because the money has already left.
    /// </summary>
    public async Task<Result> ReopenAsync(long periodId, string reason, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .Include(p => p.Records)
            .FirstOrDefaultAsync(p => p.Id == periodId, ct);

        if (period is null) return Result.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status is not (DocumentStatus.Approved or DocumentStatus.Closed))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only an approved or closed salary run can be reopened. This one is {period.Status}.");
        }

        if (period.Records.Any(r => r.PaidAmount > 0))
        {
            return Result.Fail("ALREADY_PAID",
                "Salaries in this period have already been paid, so the run cannot be reopened.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (period.IsPosted && period.JournalEntryId is { } journalId)
        {
            var reversal = await gl.ReverseAsync(journalId, $"Salary run {period.Year}-{period.Month:00} reopened. {reason}", ct);
            if (reversal.IsFailure)
            {
                await transaction.RollbackAsync(ct);
                return Result.Fail(reversal.ErrorCode!, reversal.ErrorMessage!, reversal.Details);
            }

            period.IsPosted = false;
            period.JournalEntryId = null;
        }

        await approvals.CancelAsync(Type, period.Id, ct);

        period.Status = DocumentStatus.Draft;
        period.ApprovedOn = null;
        period.ApprovedBy = null;
        period.ClosedOn = null;
        period.ClosedBy = null;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALARY_REOPENED", nameof(SalaryPeriod), period.Id, null, reason, ct);
        return Result.Success();
    }

    public async Task<Result> CloseAsync(long periodId, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .Include(p => p.Records)
            .FirstOrDefaultAsync(p => p.Id == periodId, ct);

        if (period is null) return Result.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status != DocumentStatus.Approved)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only an approved salary run can be closed. This one is {period.Status}.");
        }

        var unpaid = period.Records.Count(r => r.PaidAmount < r.NetSalary);
        if (unpaid > 0)
        {
            return Result.Fail("UNPAID_RECORDS",
                $"{unpaid} salary records are not fully paid. Settle them before closing the period.");
        }

        period.Status = DocumentStatus.Closed;
        period.ClosedOn = clock.UtcNow;
        period.ClosedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALARY_CLOSED", nameof(SalaryPeriod), period.Id, ct: ct);
        return Result.Success();
    }

    public async Task<Result<int>> PayBatchAsync(
        long periodId, PaySalaryBatchRequest request, CancellationToken ct = default)
    {
        var period = await db.SalaryPeriods
            .Include(p => p.Records)
            .FirstOrDefaultAsync(p => p.Id == periodId, ct);

        if (period is null) return Result<int>.Fail("NOT_FOUND", "Salary period not found.");

        if (period.Status != DocumentStatus.Approved)
        {
            return Result<int>.Fail("NOT_APPROVED", "Salaries can only be paid once the run has been approved.");
        }

        var targets = request.SalaryRecordIds is { Count: > 0 }
            ? period.Records.Where(r => request.SalaryRecordIds.Contains(r.Id)).ToList()
            : period.Records.ToList();

        // Anyone already settled is skipped rather than double paid.
        targets = targets.Where(r => r.PaidAmount < r.NetSalary).ToList();

        if (targets.Count == 0)
        {
            return Result<int>.Fail("NOTHING_TO_PAY", "Every selected salary record is already fully paid.");
        }

        await using var transaction = await db.BeginTransactionAsync(ct);

        foreach (var record in targets)
        {
            var outstanding = record.NetSalary - record.PaidAmount;

            db.SalaryPayments.Add(new SalaryPayment
            {
                SalaryRecordId = record.Id,
                PaymentNo = await numbers.NextAsync(TransactionTypeCode.PaymentVoucher, request.PayDate, ct),
                PayDate = request.PayDate,
                Amount = outstanding,
                Method = (PaymentMethod)request.Method,
                BankId = request.BankId,
                ReferenceNo = request.ReferenceNo
            });

            record.PaidAmount += outstanding;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALARY_PAID_BATCH", nameof(SalaryPeriod), period.Id,
            null, $"{targets.Count} employees paid on {request.PayDate:yyyy-MM-dd}", ct);

        return Result<int>.Success(targets.Count);
    }

    public async Task<Result> PayRecordAsync(
        long recordId, SalaryPaymentRequest request, CancellationToken ct = default)
    {
        var record = await db.SalaryRecords
            .Include(r => r.SalaryPeriod)
            .FirstOrDefaultAsync(r => r.Id == recordId, ct);

        if (record is null) return Result.Fail("NOT_FOUND", "Salary record not found.");

        if (record.SalaryPeriod.Status != DocumentStatus.Approved)
        {
            return Result.Fail("NOT_APPROVED", "Salaries can only be paid once the run has been approved.");
        }

        if (request.Amount <= 0) return Result.Fail("INVALID_AMOUNT", "The payment amount must be above zero.");

        var outstanding = record.NetSalary - record.PaidAmount;
        if (request.Amount > outstanding)
        {
            return Result.Fail("OVERPAYMENT",
                $"Paying {request.Amount:N2} exceeds the outstanding {outstanding:N2}.");
        }

        db.SalaryPayments.Add(new SalaryPayment
        {
            SalaryRecordId = record.Id,
            PaymentNo = await numbers.NextAsync(TransactionTypeCode.PaymentVoucher, request.PayDate, ct),
            PayDate = request.PayDate,
            Amount = request.Amount,
            Method = (PaymentMethod)request.Method,
            BankId = request.BankId,
            ReferenceNo = request.ReferenceNo,
            Remarks = request.Remarks
        });

        record.PaidAmount += request.Amount;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SALARY_PAID", nameof(SalaryRecord), record.Id,
            null, $"{request.Amount:N2} paid on {request.PayDate:yyyy-MM-dd}", ct);

        return Result.Success();
    }

    /// <summary>
    /// Posts the whole month as one journal: the cost of pay and employer contributions on the
    /// debit side, and what is owed to staff and to the funds on the credit side.
    /// </summary>
    private async Task<Result> PostAsync(SalaryPeriod period, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        var basic = Round(period.Records.Sum(r => r.EarnedBasic + r.TotalAllowances));
        var overtime = Round(period.Records.Sum(r => r.OvertimeAmount));
        var epfEmployee = Round(period.Records.Sum(r => r.EpfEmployeeAmount));
        var epfEmployer = Round(period.Records.Sum(r => r.EpfEmployerAmount));
        var etfEmployer = Round(period.Records.Sum(r => r.EtfEmployerAmount));
        var otherDeductions = Round(period.Records.Sum(r => r.TotalDeductions - r.EpfEmployeeAmount));
        var net = Round(period.Records.Sum(r => r.NetSalary));

        var documentNo = $"SAL-{period.Year}-{period.Month:00}";
        var narration = $"Payroll for {period.Year}-{period.Month:00}, {period.Records.Count} employees";

        var lines = new List<PostingLine>
        {
            new(GlMappingSlot.SalaryExpense, basic, 0, narration),
            new(GlMappingSlot.OvertimeExpense, overtime, 0, narration),
            new(GlMappingSlot.EpfEmployerExpense, epfEmployer, 0, narration),
            new(GlMappingSlot.EtfEmployerExpense, etfEmployer, 0, narration),
            new(GlMappingSlot.SalaryPayable, 0, net, narration),
            new(GlMappingSlot.EpfEmployeePayable, 0, epfEmployee, narration),
            new(GlMappingSlot.EpfEmployerPayable, 0, epfEmployer, narration),
            new(GlMappingSlot.EtfEmployerPayable, 0, etfEmployer, narration)
        };

        // Loan and advance recoveries reduce what is paid out; they settle against general
        // expense unless the plant maps them elsewhere.
        if (otherDeductions != 0)
        {
            lines.Add(new PostingLine(GlMappingSlot.GeneralExpense, 0, otherDeductions,
                $"Staff deductions recovered, {narration}"));
        }

        var glResult = await gl.PostAsync(new PostingRequest(
            Type, period.Id, documentNo, period.EndDate, narration, lines), ct);

        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        period.Status = DocumentStatus.Approved;
        period.ApprovedOn = clock.UtcNow;
        period.ApprovedBy = currentUser.UserId;
        period.IsPosted = true;
        period.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("SALARY_POSTED", nameof(SalaryPeriod), period.Id, documentNo,
            $"Net payable {net:N2}, employer cost {Round(basic + overtime + epfEmployer + etfEmployer):N2}", ct);

        return Result.Success();
    }

    private async Task<List<EmployeeSnapshot>> LoadEmployeesAsync(
        IReadOnlyList<long>? employeeIds, DateOnly periodEnd, CancellationToken ct)
    {
        var source = db.Employees
            .AsNoTracking()
            .Where(e => e.IsActive
                        && e.JoinedDate <= periodEnd
                        && (e.ResignedDate == null || e.ResignedDate >= periodEnd));

        if (employeeIds is { Count: > 0 })
        {
            source = source.Where(e => employeeIds.Contains(e.Id));
        }

        return await source
            .Select(e => new EmployeeSnapshot(
                e.Id, e.SalaryType, e.BasicSalary, e.DailyRate, e.HourlyRate, e.OvertimeRate,
                e.IsEpfEligible, e.IsEtfEligible,
                e.SalaryComponents
                    .Where(c => c.IsActive && c.SalaryComponent.IsActive)
                    .Select(c => new ComponentSnapshot(
                        c.SalaryComponentId, c.SalaryComponent.Name, c.SalaryComponent.ComponentType,
                        c.SalaryComponent.CalculationType, c.Value,
                        c.SalaryComponent.IsEpfLiable, c.SalaryComponent.AffectsGross))
                    .ToList()))
            .ToListAsync(ct);
    }

    private async Task<Dictionary<long, AttendanceTotals>> LoadAttendanceAsync(
        List<long> employeeIds, DateOnly from, DateOnly to, CancellationToken ct)
        => await db.AttendanceDaily
            .AsNoTracking()
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.WorkDate >= from && a.WorkDate <= to)
            .GroupBy(a => a.EmployeeId)
            .Select(g => new
            {
                EmployeeId = g.Key,
                Totals = new AttendanceTotals
                {
                    PresentDays = g.Count(x => x.Status == AttendanceStatus.Present),
                    HalfDays = g.Count(x => x.Status == AttendanceStatus.HalfDay),
                    AbsentDays = g.Count(x => x.Status == AttendanceStatus.Absent),
                    LeaveDays = g.Count(x => x.Status == AttendanceStatus.Leave),
                    HolidayDays = g.Count(x => x.Status == AttendanceStatus.Holiday),
                    WorkedHours = g.Sum(x => x.WorkedHours),
                    OvertimeHours = g.Sum(x =>
                        x.ManualOvertimeHours > 0 ? x.ManualOvertimeHours : x.SystemOvertimeHours)
                }
            })
            .ToDictionaryAsync(x => x.EmployeeId, x => x.Totals, ct);

    /// <summary>Calendar days in the month less declared holidays, which is the proration base.</summary>
    private async Task<int> CountWorkingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var totalDays = to.DayNumber - from.DayNumber + 1;
        var holidays = await db.Holidays.CountAsync(h => h.HolidayDate >= from && h.HolidayDate <= to, ct);
        return Math.Max(1, totalDays - holidays);
    }

    /// <summary>
    /// Expressions rather than methods: see the note in AttendanceService. Held as a method the
    /// call is opaque to EF, the projection is evaluated client side against an entity whose
    /// navigations were never loaded, and r.Employee throws while p.Records silently counts zero.
    /// </summary>
    private static readonly Expression<Func<SalaryPeriod, SalaryPeriodDto>> ProjectPeriod = p => new SalaryPeriodDto(
        p.Id, p.Year, p.Month, $"{p.Year}-{p.Month:00}", p.StartDate, p.EndDate,
        (int)p.Status, p.Status.ToString(), p.CalculatedOn, p.ApprovedOn, p.ClosedOn, p.IsPosted,
        p.Records.Count,
        p.Records.Sum(r => r.GrossSalary),
        p.Records.Sum(r => r.NetSalary),
        p.Records.Sum(r => r.EmployerCost),
        p.Records.Sum(r => r.PaidAmount));

    private static readonly Expression<Func<SalaryRecord, SalaryRecordDto>> ProjectRecord = r => new SalaryRecordDto(
        r.Id, r.SalaryPeriodId, r.EmployeeId, r.Employee.EmployeeCode, r.Employee.FullName,
        r.Employee.Department != null ? r.Employee.Department.Name : null,
        r.WorkingDays, r.DaysWorked, r.DaysAbsent, r.LeaveDays,
        (int)r.SalaryType, r.BasicSalary, r.EarnedBasic,
        r.OvertimeHours, r.OvertimeRate, r.OvertimeAmount,
        r.TotalAllowances, r.GrossSalary, r.EpfBase,
        r.EpfEmployeeAmount, r.EpfEmployerAmount, r.EtfEmployerAmount,
        r.TotalDeductions, r.NetSalary, r.EmployerCost, r.PaidAmount,
        r.NetSalary - r.PaidAmount, r.Remarks,
        r.Components.Select(c => new SalaryRecordComponentDto(
            c.Id, c.SalaryComponentId, c.ComponentName,
            (int)c.ComponentType, c.ComponentType.ToString(), c.Amount, c.IsEpfLiable)).ToList());

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed record EmployeeSnapshot(
        long Id, SalaryType SalaryType, decimal BasicSalary, decimal DailyRate, decimal HourlyRate,
        decimal OvertimeRate, bool IsEpfEligible, bool IsEtfEligible, List<ComponentSnapshot> Components);

    private sealed record ComponentSnapshot(
        long Id, string Name, SalaryComponentType ComponentType, SalaryCalculationType CalculationType,
        decimal Value, bool IsEpfLiable, bool AffectsGross);

    private sealed class AttendanceTotals
    {
        public int PresentDays { get; init; }
        public int HalfDays { get; init; }
        public int AbsentDays { get; init; }
        public int LeaveDays { get; init; }
        public int HolidayDays { get; init; }
        public decimal WorkedHours { get; init; }
        public decimal OvertimeHours { get; init; }
    }
}
