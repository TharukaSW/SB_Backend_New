using System.Linq.Expressions;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Hr;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Hr;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Hr;

public interface IAttendanceService
{
    Task<Result<AttendanceDto>> ClockInAsync(ClockRequest request, CancellationToken ct = default);
    Task<Result<AttendanceDto>> ClockOutAsync(ClockRequest request, CancellationToken ct = default);
    Task<Result<AttendanceDto>> SaveManualAsync(ManualAttendanceRequest request, CancellationToken ct = default);
    Task<Result> UpdateOvertimeAsync(long id, UpdateOvertimeRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<PagedResult<AttendanceDto>> GetPagedAsync(AttendanceQuery query, CancellationToken ct = default);
    Task<AttendanceTodayDto> GetTodayAsync(CancellationToken ct = default);
    /// <summary>Type-ahead for the terminal field: matches a code, an NIC or a name.</summary>
    Task<IReadOnlyList<EmployeeSearchResultDto>> SearchAsync(string? term, CancellationToken ct = default);
    Task<IReadOnlyList<AttendanceSummaryRowDto>> GetSummaryAsync(
        DateOnly fromDate, DateOnly toDate, long? departmentId, CancellationToken ct = default);
    /// <summary>Creates absent rows for anyone with no record on a date, so the salary run sees a complete month.</summary>
    Task<Result<int>> MarkAbsenteesAsync(DateOnly workDate, CancellationToken ct = default);
}

/// <summary>
/// Daily attendance.
///
/// The clock figure and any supervisor correction are kept in separate columns rather than one
/// being overwritten by the other. That means an adjustment never destroys the evidence, and
/// the salary run and the attendance report can both show what was recorded and what was paid.
/// </summary>
public sealed class AttendanceService(
    IApplicationDbContext db,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IAttendanceService
{
    /// <summary>Enough suggestions to disambiguate a common name, few enough to scan by eye.</summary>
    private const int MaxSuggestions = 10;

    public async Task<Result<AttendanceDto>> ClockInAsync(ClockRequest request, CancellationToken ct = default)
    {
        var employee = await FindEmployeeAsync(request.EmployeeIdentifier, ct);
        if (employee is null)
        {
            return Result<AttendanceDto>.Fail("EMPLOYEE_NOT_FOUND",
                $"No active employee matches '{request.EmployeeIdentifier}'.");
        }

        var now = clock.Now;
        var workDate = clock.Today;

        var record = await db.AttendanceDaily
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.WorkDate == workDate, ct);

        if (record?.TimeIn is not null)
        {
            return Result<AttendanceDto>.Fail("ALREADY_CLOCKED_IN",
                $"{employee.FullName} already clocked in at {record.TimeIn:HH:mm}.");
        }

        if (record is null)
        {
            record = new AttendanceDaily
            {
                EmployeeId = employee.Id,
                WorkDate = workDate,
                Status = AttendanceStatus.Present
            };
            db.AttendanceDaily.Add(record);
        }

        record.TimeIn = now;
        record.Status = AttendanceStatus.Present;
        record.RecordedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_CLOCK_IN", nameof(AttendanceDaily), record.Id,
            employee.EmployeeCode, $"In at {now:HH:mm}", ct);

        return Result<AttendanceDto>.Success(await MapAsync(record.Id, ct));
    }

    public async Task<Result<AttendanceDto>> ClockOutAsync(ClockRequest request, CancellationToken ct = default)
    {
        var employee = await FindEmployeeAsync(request.EmployeeIdentifier, ct);
        if (employee is null)
        {
            return Result<AttendanceDto>.Fail("EMPLOYEE_NOT_FOUND",
                $"No active employee matches '{request.EmployeeIdentifier}'.");
        }

        var now = clock.Now;
        var workDate = clock.Today;

        var record = await db.AttendanceDaily
            .FirstOrDefaultAsync(a => a.EmployeeId == employee.Id && a.WorkDate == workDate, ct);

        if (record?.TimeIn is null)
        {
            return Result<AttendanceDto>.Fail("NOT_CLOCKED_IN",
                $"{employee.FullName} has not clocked in today.");
        }

        if (record.TimeOut is not null)
        {
            return Result<AttendanceDto>.Fail("ALREADY_CLOCKED_OUT",
                $"{employee.FullName} already clocked out at {record.TimeOut:HH:mm}.");
        }

        record.TimeOut = now;
        ApplyHours(record, await StandardHoursAsync(ct));
        record.RecordedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_CLOCK_OUT", nameof(AttendanceDaily), record.Id,
            employee.EmployeeCode, $"Out at {now:HH:mm}, worked {record.WorkedHours:N2}h", ct);

        return Result<AttendanceDto>.Success(await MapAsync(record.Id, ct));
    }

    /// <summary>
    /// Supervisor entry for someone who missed the terminal, or for a leave or holiday day.
    /// Upserts on employee and date, which the unique index guarantees is the only combination.
    /// </summary>
    public async Task<Result<AttendanceDto>> SaveManualAsync(
        ManualAttendanceRequest request, CancellationToken ct = default)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == request.EmployeeId && e.IsActive, ct))
        {
            return Result<AttendanceDto>.Fail("EMPLOYEE_NOT_FOUND", "The selected employee does not exist or is inactive.");
        }

        if (request.WorkDate > clock.Today)
        {
            return Result<AttendanceDto>.Fail("FUTURE_DATE", "Attendance cannot be recorded for a future date.");
        }

        if (request.TimeIn is { } inAt && request.TimeOut is { } outAt && outAt < inAt)
        {
            return Result<AttendanceDto>.Fail("INVALID_TIMES", "The clock out time is before the clock in time.");
        }

        if (request.ManualOvertimeHours < 0)
        {
            return Result<AttendanceDto>.Fail("INVALID_OVERTIME", "Overtime hours cannot be negative.");
        }

        if (await IsPeriodLockedAsync(request.WorkDate, ct))
        {
            return Result<AttendanceDto>.Fail("PERIOD_LOCKED",
                "Salary for this month has already been approved, so attendance can no longer be changed.");
        }

        var record = await db.AttendanceDaily
            .FirstOrDefaultAsync(a => a.EmployeeId == request.EmployeeId && a.WorkDate == request.WorkDate, ct);

        if (record is null)
        {
            record = new AttendanceDaily { EmployeeId = request.EmployeeId, WorkDate = request.WorkDate };
            db.AttendanceDaily.Add(record);
        }

        record.TimeIn = request.TimeIn;
        record.TimeOut = request.TimeOut;
        record.ManualOvertimeHours = request.ManualOvertimeHours;
        record.Status = (AttendanceStatus)request.Status;
        record.Remarks = request.Remarks;
        record.RecordedBy = currentUser.UserId;

        ApplyHours(record, await StandardHoursAsync(ct));

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_MANUAL", nameof(AttendanceDaily), record.Id,
            null, $"{request.WorkDate:yyyy-MM-dd} marked {record.Status}", ct);

        return Result<AttendanceDto>.Success(await MapAsync(record.Id, ct));
    }

    public async Task<Result> UpdateOvertimeAsync(
        long id, UpdateOvertimeRequest request, CancellationToken ct = default)
    {
        var record = await db.AttendanceDaily.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (record is null) return Result.Fail("NOT_FOUND", "Attendance record not found.");

        if (request.ManualOvertimeHours < 0)
        {
            return Result.Fail("INVALID_OVERTIME", "Overtime hours cannot be negative.");
        }

        if (await IsPeriodLockedAsync(record.WorkDate, ct))
        {
            return Result.Fail("PERIOD_LOCKED",
                "Salary for this month has already been approved, so overtime can no longer be changed.");
        }

        record.ManualOvertimeHours = request.ManualOvertimeHours;
        record.Remarks = request.Remarks;
        record.RecordedBy = currentUser.UserId;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_OT_ADJUSTED", nameof(AttendanceDaily), record.Id,
            null, $"Overtime set to {request.ManualOvertimeHours:N2}h. {request.Remarks}", ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var record = await db.AttendanceDaily.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (record is null) return Result.Fail("NOT_FOUND", "Attendance record not found.");

        if (await IsPeriodLockedAsync(record.WorkDate, ct))
        {
            return Result.Fail("PERIOD_LOCKED",
                "Salary for this month has already been approved, so attendance can no longer be removed.");
        }

        db.AttendanceDaily.Remove(record);
        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_DELETED", nameof(AttendanceDaily), id, ct: ct);
        return Result.Success();
    }

    public async Task<PagedResult<AttendanceDto>> GetPagedAsync(
        AttendanceQuery query, CancellationToken ct = default)
    {
        var source = db.AttendanceDaily.AsNoTracking();

        if (query.EmployeeId is { } employeeId) source = source.Where(a => a.EmployeeId == employeeId);
        if (query.DepartmentId is { } departmentId) source = source.Where(a => a.Employee.DepartmentId == departmentId);
        if (query.Status is { } status) source = source.Where(a => (int)a.Status == status);
        if (query.FromDate is { } from) source = source.Where(a => a.WorkDate >= from);
        if (query.ToDate is { } to) source = source.Where(a => a.WorkDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(a =>
                a.Employee.EmployeeCode.Contains(term) || a.Employee.FullName.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(a => a.WorkDate).ThenBy(a => a.Employee.FullName)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(Projection)
            .ToListAsync(ct);

        return PagedResult<AttendanceDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<AttendanceTodayDto> GetTodayAsync(CancellationToken ct = default)
    {
        var today = clock.Today;

        var records = await db.AttendanceDaily
            .AsNoTracking()
            .Where(a => a.WorkDate == today)
            .OrderBy(a => a.Employee.FullName)
            .Select(Projection)
            .ToListAsync(ct);

        var activeStaff = await db.Employees.CountAsync(e => e.IsActive, ct);
        var clockedIn = records.Count(r => r.TimeIn is not null && r.TimeOut is null);
        var clockedOut = records.Count(r => r.TimeOut is not null);

        return new AttendanceTodayDto(
            today, activeStaff, clockedIn, clockedOut,
            NotArrived: Math.Max(0, activeStaff - records.Count(r => r.TimeIn is not null)),
            Records: records);
    }

    /// <summary>
    /// Backs the terminal's type-ahead. It searches the same three fields the clock itself
    /// accepts, so anything that can be typed into the field can also be found by typing it,
    /// and returns today's row alongside so the list can show who is already in.
    /// </summary>
    public async Task<IReadOnlyList<EmployeeSearchResultDto>> SearchAsync(
        string? term, CancellationToken ct = default)
    {
        var source = db.Employees.AsNoTracking().Where(e => e.IsActive);

        if (!string.IsNullOrWhiteSpace(term))
        {
            var text = term.Trim();
            source = source.Where(e =>
                e.EmployeeCode.Contains(text)
                || e.FullName.Contains(text)
                || (e.Nic != null && e.Nic.Contains(text)));
        }

        var matches = await source
            .OrderBy(e => e.FullName)
            .Take(MaxSuggestions)
            .Select(e => new
            {
                e.Id,
                e.EmployeeCode,
                e.FullName,
                DepartmentName = e.Department != null ? e.Department.Name : null
            })
            .ToListAsync(ct);

        if (matches.Count == 0) return [];

        // Today's clock is fetched for the shortlist rather than joined into the search, which
        // keeps the suggestion query a plain indexed scan over the employee master.
        var today = clock.Today;
        var employeeIds = matches.Select(m => m.Id).ToList();

        var clocked = await db.AttendanceDaily
            .AsNoTracking()
            .Where(a => a.WorkDate == today && employeeIds.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.TimeIn, a.TimeOut })
            .ToDictionaryAsync(a => a.EmployeeId, ct);

        return matches
            .Select(m =>
            {
                clocked.TryGetValue(m.Id, out var state);
                return new EmployeeSearchResultDto(
                    m.Id, m.EmployeeCode, m.FullName, m.DepartmentName,
                    state?.TimeIn, state?.TimeOut);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<AttendanceSummaryRowDto>> GetSummaryAsync(
        DateOnly fromDate, DateOnly toDate, long? departmentId, CancellationToken ct = default)
    {
        var source = db.AttendanceDaily
            .AsNoTracking()
            .Where(a => a.WorkDate >= fromDate && a.WorkDate <= toDate);

        if (departmentId is { } id) source = source.Where(a => a.Employee.DepartmentId == id);

        // Grouped on the employee key alone. Putting the employee's own columns in the key drags
        // the optional department into it as a left join, and that whole shape has no single
        // GROUP BY on the server, so the names are attached in a second pass instead.
        var totals = await source
            .GroupBy(a => a.EmployeeId)
            .Select(g => new
            {
                EmployeeId = g.Key,
                PresentDays = g.Count(x => x.Status == AttendanceStatus.Present),
                AbsentDays = g.Count(x => x.Status == AttendanceStatus.Absent),
                HalfDays = g.Count(x => x.Status == AttendanceStatus.HalfDay),
                LeaveDays = g.Count(x => x.Status == AttendanceStatus.Leave),
                WorkedHours = g.Sum(x => x.WorkedHours),
                OvertimeHours = g.Sum(x => x.ManualOvertimeHours > 0
                    ? x.ManualOvertimeHours
                    : x.SystemOvertimeHours)
            })
            .ToListAsync(ct);

        if (totals.Count == 0) return [];

        var employeeIds = totals.Select(t => t.EmployeeId).ToList();

        var staff = await db.Employees
            .AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id))
            .Select(e => new
            {
                e.Id,
                e.EmployeeCode,
                e.FullName,
                DepartmentName = e.Department != null ? e.Department.Name : null
            })
            .ToDictionaryAsync(e => e.Id, ct);

        return totals
            .Where(t => staff.ContainsKey(t.EmployeeId))
            .Select(t =>
            {
                var employee = staff[t.EmployeeId];
                return new AttendanceSummaryRowDto(
                    t.EmployeeId, employee.EmployeeCode, employee.FullName, employee.DepartmentName,
                    t.PresentDays, t.AbsentDays, t.HalfDays, t.LeaveDays,
                    t.WorkedHours, t.OvertimeHours);
            })
            .OrderBy(r => r.EmployeeName)
            .ToList();
    }

    /// <summary>
    /// Fills the gaps for a date so the salary run does not have to guess. A day that is a
    /// declared holiday is marked as such rather than as an absence.
    /// </summary>
    public async Task<Result<int>> MarkAbsenteesAsync(DateOnly workDate, CancellationToken ct = default)
    {
        if (workDate > clock.Today)
        {
            return Result<int>.Fail("FUTURE_DATE", "Absentees cannot be marked for a future date.");
        }

        var isHoliday = await db.Holidays.AnyAsync(h => h.HolidayDate == workDate, ct);

        var recorded = await db.AttendanceDaily
            .Where(a => a.WorkDate == workDate)
            .Select(a => a.EmployeeId)
            .ToListAsync(ct);

        var missing = await db.Employees
            .Where(e => e.IsActive
                        && e.JoinedDate <= workDate
                        && (e.ResignedDate == null || e.ResignedDate >= workDate)
                        && !recorded.Contains(e.Id))
            .Select(e => e.Id)
            .ToListAsync(ct);

        if (missing.Count == 0) return Result<int>.Success(0);

        foreach (var employeeId in missing)
        {
            db.AttendanceDaily.Add(new AttendanceDaily
            {
                EmployeeId = employeeId,
                WorkDate = workDate,
                Status = isHoliday ? AttendanceStatus.Holiday : AttendanceStatus.Absent,
                Remarks = isHoliday ? "Declared holiday" : "Marked absent automatically",
                RecordedBy = currentUser.UserId
            });
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("ATTENDANCE_ABSENTEES_MARKED", nameof(AttendanceDaily), null,
            null, $"{missing.Count} records created for {workDate:yyyy-MM-dd}", ct);

        return Result<int>.Success(missing.Count);
    }

    /// <summary>
    /// Derives worked and overtime hours from the clock. Hours beyond the standard day become
    /// overtime; the worked figure itself is capped so a long shift does not pay twice.
    /// </summary>
    private static void ApplyHours(AttendanceDaily record, int standardHours)
    {
        if (record.TimeIn is null || record.TimeOut is null)
        {
            record.WorkedHours = 0;
            record.SystemOvertimeHours = 0;
            return;
        }

        var elapsed = (decimal)(record.TimeOut.Value - record.TimeIn.Value).TotalHours;
        if (elapsed < 0) elapsed = 0;

        var total = Math.Round(elapsed, 2, MidpointRounding.AwayFromZero);

        record.WorkedHours = Math.Min(total, standardHours);
        record.SystemOvertimeHours = Math.Max(0, total - standardHours);

        if (record.Status == AttendanceStatus.Present && record.WorkedHours <= standardHours / 2m)
        {
            record.Status = AttendanceStatus.HalfDay;
        }
    }

    private async Task<int> StandardHoursAsync(CancellationToken ct)
        => await db.Companies.Select(c => c.StandardWorkHoursPerDay).FirstOrDefaultAsync(ct) is var hours and > 0
            ? hours
            : 8;

    /// <summary>Approved or closed payroll freezes the attendance it was calculated from.</summary>
    private Task<bool> IsPeriodLockedAsync(DateOnly workDate, CancellationToken ct)
        => db.SalaryPeriods.AnyAsync(
            p => p.Year == workDate.Year
                 && p.Month == workDate.Month
                 && (p.Status == DocumentStatus.Approved || p.Status == DocumentStatus.Closed), ct);

    /// <summary>Accepts a code, an exact name or a partial name, so a terminal scan and a search both work.</summary>
    private async Task<Employee?> FindEmployeeAsync(string identifier, CancellationToken ct)
    {
        var term = identifier.Trim();

        return await db.Employees.FirstOrDefaultAsync(
                   e => e.IsActive && e.EmployeeCode == term, ct)
               ?? await db.Employees.FirstOrDefaultAsync(
                   e => e.IsActive && e.Nic == term, ct)
               ?? await db.Employees.FirstOrDefaultAsync(
                   e => e.IsActive && e.FullName == term, ct);
    }

    private async Task<AttendanceDto> MapAsync(long id, CancellationToken ct)
        => await db.AttendanceDaily
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(Projection)
            .FirstAsync(ct);

    /// <summary>
    /// Single projection so the list, the board and the single record all return the same shape.
    ///
    /// It is an expression and not a method on purpose. A method call inside Select is opaque to
    /// EF, so the entire projection drops to the client: the entity is materialised without its
    /// navigations and a.Employee is null. Held as an expression tree, EF inlines it, turns the
    /// navigation walks into joins, and only evaluates ToString on the client.
    /// </summary>
    private static readonly Expression<Func<AttendanceDaily, AttendanceDto>> Projection = a => new AttendanceDto(
        a.Id, a.EmployeeId, a.Employee.EmployeeCode, a.Employee.FullName,
        a.Employee.Department != null ? a.Employee.Department.Name : null,
        a.WorkDate, a.TimeIn, a.TimeOut,
        a.WorkedHours, a.SystemOvertimeHours, a.ManualOvertimeHours,
        a.ManualOvertimeHours > 0 ? a.ManualOvertimeHours : a.SystemOvertimeHours,
        (int)a.Status, a.Status.ToString(), a.Remarks);
}
