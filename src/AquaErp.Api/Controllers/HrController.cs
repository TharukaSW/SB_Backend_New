using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Hr;
using AquaErp.Application.Services.Hr;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

[ApiController]
[Route("api/employees")]
[Authorize]
public sealed class EmployeesController(IEmployeeService employees) : ControllerBase
{
    [HttpGet]
    [RequirePermission("EMPLOYEE")]
    public async Task<IActionResult> Get([FromQuery] EmployeeQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await employees.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("EMPLOYEE")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var employee = await employees.GetByIdAsync(id, ct);
        return employee is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Employee not found."))
            : Ok(ApiResponse<EmployeeDetailDto>.Ok(employee));
    }

    [HttpPost]
    [RequirePermission("EMPLOYEE", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveEmployeeRequest request, CancellationToken ct)
        => (await employees.CreateAsync(request, ct)).ToActionResult("Employee created.");

    [HttpPut("{id:long}")]
    [RequirePermission("EMPLOYEE", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveEmployeeRequest request, CancellationToken ct)
        => (await employees.UpdateAsync(id, request, ct)).ToActionResult("Employee updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("EMPLOYEE", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await employees.DeleteAsync(id, ct)).ToActionResult("Employee deleted.");

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string? search, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await employees.LookupAsync(search, ct)));

    [HttpGet("next-code")]
    [RequirePermission("EMPLOYEE", FormAction.Insert)]
    public async Task<IActionResult> NextCode(CancellationToken ct)
        => Ok(ApiResponse<string>.Ok(await employees.NextCodeAsync(ct)));
}

/// <summary>
/// The attendance terminal and register. Clock in and out are guarded by insert rather than
/// modify, so a shop floor terminal account can record attendance without being able to correct it.
/// </summary>
[ApiController]
[Route("api/attendance")]
[Authorize]
public sealed class AttendanceController(IAttendanceService attendance) : ControllerBase
{
    [HttpPost("clock-in")]
    [RequirePermission("ATTENDANCE", FormAction.Insert)]
    public async Task<IActionResult> ClockIn(ClockRequest request, CancellationToken ct)
        => (await attendance.ClockInAsync(request, ct)).ToActionResult("Clocked in.");

    [HttpPost("clock-out")]
    [RequirePermission("ATTENDANCE", FormAction.Insert)]
    public async Task<IActionResult> ClockOut(ClockRequest request, CancellationToken ct)
        => (await attendance.ClockOutAsync(request, ct)).ToActionResult("Clocked out.");

    /// <summary>Live board of who is in, who has left and who has not arrived.</summary>
    [HttpGet("today")]
    [RequirePermission("ATTENDANCE")]
    public async Task<IActionResult> Today(CancellationToken ct)
        => Ok(ApiResponse<AttendanceTodayDto>.Ok(await attendance.GetTodayAsync(ct)));

    /// <summary>Type-ahead for the terminal field. Guarded by the terminal's own form, not the
    /// register's, so a shop floor account that may only clock can still find people.</summary>
    [HttpGet("search")]
    [RequirePermission("ATTENDANCE")]
    public async Task<IActionResult> Search([FromQuery] string? term, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await attendance.SearchAsync(term, ct)));

    [HttpGet]
    [RequirePermission("ATTENDANCE_REGISTER")]
    public async Task<IActionResult> Get([FromQuery] AttendanceQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await attendance.GetPagedAsync(query, ct)));

    [HttpPost]
    [RequirePermission("ATTENDANCE_REGISTER", FormAction.Insert)]
    public async Task<IActionResult> SaveManual(ManualAttendanceRequest request, CancellationToken ct)
        => (await attendance.SaveManualAsync(request, ct)).ToActionResult("Attendance saved.");

    [HttpPut("{id:long}/overtime")]
    [RequirePermission("ATTENDANCE_REGISTER", FormAction.Modify)]
    public async Task<IActionResult> UpdateOvertime(long id, UpdateOvertimeRequest request, CancellationToken ct)
        => (await attendance.UpdateOvertimeAsync(id, request, ct)).ToActionResult("Overtime updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("ATTENDANCE_REGISTER", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await attendance.DeleteAsync(id, ct)).ToActionResult("Attendance record removed.");

    [HttpGet("summary")]
    [RequirePermission("ATTENDANCE_REGISTER")]
    public async Task<IActionResult> Summary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] long? departmentId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await attendance.GetSummaryAsync(fromDate, toDate, departmentId, ct)));

    /// <summary>Fills a day with absent records so the salary run sees a complete month.</summary>
    [HttpPost("mark-absentees")]
    [RequirePermission("ATTENDANCE_REGISTER", FormAction.Insert)]
    public async Task<IActionResult> MarkAbsentees([FromQuery] DateOnly workDate, CancellationToken ct)
        => (await attendance.MarkAbsenteesAsync(workDate, ct)).ToActionResult();
}

[ApiController]
[Route("api/salary")]
[Authorize]
public sealed class SalaryController(
    ISalaryService salary,
    ISalaryComponentService components,
    IHolidayService holidays) : ControllerBase
{
    [HttpGet("periods")]
    [RequirePermission("SALARY_RUN")]
    public async Task<IActionResult> GetPeriods([FromQuery] int? year, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await salary.GetPeriodsAsync(year, ct)));

    [HttpGet("periods/{year:int}/{month:int}")]
    [RequirePermission("SALARY_RUN")]
    public async Task<IActionResult> GetPeriod(int year, int month, CancellationToken ct)
    {
        var period = await salary.GetPeriodAsync(year, month, ct);
        return period is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "That salary period has not been created yet."))
            : Ok(ApiResponse<SalaryPeriodDto>.Ok(period));
    }

    [HttpGet("periods/{periodId:long}/records")]
    [RequirePermission("SALARY_RUN")]
    public async Task<IActionResult> GetRecords(long periodId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await salary.GetRecordsAsync(periodId, ct)));

    [HttpGet("records/{recordId:long}")]
    [RequirePermission("SALARY_RUN")]
    public async Task<IActionResult> GetRecord(long recordId, CancellationToken ct)
    {
        var record = await salary.GetRecordAsync(recordId, ct);
        return record is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Salary record not found."))
            : Ok(ApiResponse<SalaryRecordDto>.Ok(record));
    }

    [HttpPost("calculate")]
    [RequirePermission("SALARY_RUN", FormAction.Insert)]
    public async Task<IActionResult> Calculate(CalculateSalaryRequest request, CancellationToken ct)
        => (await salary.CalculateAsync(request, ct)).ToActionResult("Salary calculated.");

    [HttpPut("records/{recordId:long}")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> AdjustRecord(
        long recordId, AdjustSalaryRecordRequest request, CancellationToken ct)
        => (await salary.AdjustRecordAsync(recordId, request, ct)).ToActionResult("Salary record adjusted.");

    [HttpPost("periods/{periodId:long}/submit")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> Submit(long periodId, CancellationToken ct)
        => (await salary.SubmitAsync(periodId, ct)).ToActionResult("Salary run submitted.");

    [HttpPost("periods/{periodId:long}/approve")]
    [RequirePermission("SALARY_RUN", FormAction.Approve)]
    public async Task<IActionResult> Approve(long periodId, ApprovalRemarksRequest request, CancellationToken ct)
        => (await salary.ApproveAsync(periodId, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("periods/{periodId:long}/reject")]
    [RequirePermission("SALARY_RUN", FormAction.Approve)]
    public async Task<IActionResult> Reject(long periodId, ApprovalRemarksRequest request, CancellationToken ct)
        => (await salary.RejectAsync(periodId, request.Remarks ?? string.Empty, ct)).ToActionResult("Salary run rejected.");

    [HttpPost("periods/{periodId:long}/reopen")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> Reopen(long periodId, CancelDocumentRequest request, CancellationToken ct)
        => (await salary.ReopenAsync(periodId, request.Reason, ct)).ToActionResult("Salary run reopened.");

    [HttpPost("periods/{periodId:long}/close")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> Close(long periodId, CancellationToken ct)
        => (await salary.CloseAsync(periodId, ct)).ToActionResult("Salary period closed.");

    [HttpPost("periods/{periodId:long}/pay")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> PayBatch(
        long periodId, PaySalaryBatchRequest request, CancellationToken ct)
        => (await salary.PayBatchAsync(periodId, request, ct)).ToActionResult("Salaries paid.");

    [HttpPost("records/{recordId:long}/pay")]
    [RequirePermission("SALARY_RUN", FormAction.Modify)]
    public async Task<IActionResult> PayRecord(
        long recordId, SalaryPaymentRequest request, CancellationToken ct)
        => (await salary.PayRecordAsync(recordId, request, ct)).ToActionResult("Payment recorded.");

    /// <summary>Statutory contribution rates, so the client can label the deduction columns.</summary>
    [HttpGet("statutory-rates")]
    public IActionResult StatutoryRates()
        => Ok(ApiResponse<StatutoryRatesDto>.Ok(salary.GetStatutoryRates()));

    // ---------- Salary components ----------

    [HttpGet("components")]
    [RequirePermission("SALARY_COMPONENT")]
    public async Task<IActionResult> GetComponents([FromQuery] bool activeOnly, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await components.GetAllAsync(activeOnly, ct)));

    [HttpPost("components")]
    [RequirePermission("SALARY_COMPONENT", FormAction.Insert)]
    public async Task<IActionResult> CreateComponent(SaveSalaryComponentRequest request, CancellationToken ct)
        => (await components.CreateAsync(request, ct)).ToActionResult("Component created.");

    [HttpPut("components/{id:long}")]
    [RequirePermission("SALARY_COMPONENT", FormAction.Modify)]
    public async Task<IActionResult> UpdateComponent(
        long id, SaveSalaryComponentRequest request, CancellationToken ct)
        => (await components.UpdateAsync(id, request, ct)).ToActionResult("Component updated.");

    [HttpDelete("components/{id:long}")]
    [RequirePermission("SALARY_COMPONENT", FormAction.Delete)]
    public async Task<IActionResult> DeleteComponent(long id, CancellationToken ct)
        => (await components.DeleteAsync(id, ct)).ToActionResult("Component deleted.");

    // ---------- Holidays ----------

    [HttpGet("holidays")]
    [RequirePermission("HOLIDAY")]
    public async Task<IActionResult> GetHolidays([FromQuery] int year, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await holidays.GetAsync(year, ct)));

    [HttpPost("holidays")]
    [RequirePermission("HOLIDAY", FormAction.Insert)]
    public async Task<IActionResult> CreateHoliday(SaveHolidayRequest request, CancellationToken ct)
        => (await holidays.CreateAsync(request, ct)).ToActionResult("Holiday added.");

    [HttpPut("holidays/{id:long}")]
    [RequirePermission("HOLIDAY", FormAction.Modify)]
    public async Task<IActionResult> UpdateHoliday(long id, SaveHolidayRequest request, CancellationToken ct)
        => (await holidays.UpdateAsync(id, request, ct)).ToActionResult("Holiday updated.");

    [HttpDelete("holidays/{id:long}")]
    [RequirePermission("HOLIDAY", FormAction.Delete)]
    public async Task<IActionResult> DeleteHoliday(long id, CancellationToken ct)
        => (await holidays.DeleteAsync(id, ct)).ToActionResult("Holiday removed.");
}
