using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Hr;

// ---------- Employee / staff master ----------

public record EmployeeListDto(
    long Id,
    string EmployeeCode,
    string FullName,
    string? Nic,
    string? Phone,
    string? DepartmentName,
    string? DesignationName,
    DateOnly JoinedDate,
    int SalaryType,
    string SalaryTypeName,
    decimal BasicSalary,
    bool IsActive);

public record EmployeeDetailDto(
    long Id,
    string EmployeeCode,
    string FullName,
    string? Nic,
    string? Address,
    string? Phone,
    string? Email,
    DateOnly? DateOfBirth,
    DateOnly JoinedDate,
    DateOnly? ResignedDate,
    long? DepartmentId,
    string? DepartmentName,
    long? DesignationId,
    string? DesignationName,
    int SalaryType,
    decimal BasicSalary,
    decimal DailyRate,
    decimal HourlyRate,
    decimal OvertimeRate,
    bool IsEpfEligible,
    bool IsEtfEligible,
    string? EpfNo,
    string? BankName,
    string? BankBranch,
    string? BankAccountNo,
    bool IsActive,
    IReadOnlyList<EmployeeComponentDto> SalaryComponents);

public record EmployeeComponentDto(
    long Id,
    long SalaryComponentId,
    string ComponentCode,
    string ComponentName,
    int ComponentType,
    string ComponentTypeName,
    decimal Value,
    bool IsEpfLiable,
    bool IsActive);

public record SaveEmployeeRequest(
    string EmployeeCode,
    string FullName,
    string? Nic,
    string? Address,
    string? Phone,
    string? Email,
    DateOnly? DateOfBirth,
    DateOnly JoinedDate,
    DateOnly? ResignedDate,
    long? DepartmentId,
    long? DesignationId,
    int SalaryType,
    decimal BasicSalary,
    decimal DailyRate,
    decimal HourlyRate,
    decimal OvertimeRate,
    bool IsEpfEligible,
    bool IsEtfEligible,
    string? EpfNo,
    string? BankName,
    string? BankBranch,
    string? BankAccountNo,
    bool IsActive,
    IReadOnlyList<SaveEmployeeComponentRequest> SalaryComponents);

public record SaveEmployeeComponentRequest(long SalaryComponentId, decimal Value, bool IsActive);

public class EmployeeQuery : QueryParameters
{
    public long? DepartmentId { get; set; }
    public long? DesignationId { get; set; }
    public int? SalaryType { get; set; }
}

// ---------- Attendance ----------

public record AttendanceDto(
    long Id,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    DateOnly WorkDate,
    DateTime? TimeIn,
    DateTime? TimeOut,
    decimal WorkedHours,
    decimal SystemOvertimeHours,
    decimal ManualOvertimeHours,
    /// <summary>The figure that will actually be paid: the manual correction when set, otherwise the clock.</summary>
    decimal PayableOvertimeHours,
    int Status,
    string StatusName,
    string? Remarks);

/// <summary>Identifies the employee by code, badge scan or name so the terminal can accept any of them.</summary>
public record ClockRequest(string EmployeeIdentifier);

/// <summary>
/// One suggestion under the terminal field. It carries today's clock so the operator can see at
/// a glance whether the person is still to arrive, is on site, or has already left, and press the
/// right button rather than finding out from a rejected clock-in.
/// </summary>
public record EmployeeSearchResultDto(
    long EmployeeId,
    string EmployeeCode,
    string FullName,
    string? DepartmentName,
    DateTime? TimeIn,
    DateTime? TimeOut);

public record ManualAttendanceRequest(
    long EmployeeId,
    DateOnly WorkDate,
    DateTime? TimeIn,
    DateTime? TimeOut,
    decimal ManualOvertimeHours,
    int Status,
    string? Remarks);

public record UpdateOvertimeRequest(decimal ManualOvertimeHours, string? Remarks);

public class AttendanceQuery : QueryParameters
{
    public long? EmployeeId { get; set; }
    public long? DepartmentId { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public int? Status { get; set; }
}

/// <summary>Live board of who is in, who has left and who has not shown up today.</summary>
public record AttendanceTodayDto(
    DateOnly WorkDate,
    int TotalActiveStaff,
    int ClockedIn,
    int ClockedOut,
    int NotArrived,
    IReadOnlyList<AttendanceDto> Records);

public record AttendanceSummaryRowDto(
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    int PresentDays,
    int AbsentDays,
    int HalfDays,
    int LeaveDays,
    decimal TotalWorkedHours,
    decimal TotalOvertimeHours);

// ---------- Salary ----------

public record SalaryComponentDto(
    long Id,
    string Code,
    string Name,
    int ComponentType,
    string ComponentTypeName,
    int CalculationType,
    string CalculationTypeName,
    decimal DefaultValue,
    bool IsEpfLiable,
    bool AffectsGross,
    bool IsActive);

public record SaveSalaryComponentRequest(
    string Code,
    string Name,
    int ComponentType,
    int CalculationType,
    decimal DefaultValue,
    bool IsEpfLiable,
    bool AffectsGross,
    bool IsActive);

public record SalaryPeriodDto(
    long Id,
    int Year,
    int Month,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    int Status,
    string StatusName,
    DateTime? CalculatedOn,
    DateTime? ApprovedOn,
    DateTime? ClosedOn,
    bool IsPosted,
    int EmployeeCount,
    decimal TotalGross,
    decimal TotalNet,
    decimal TotalEmployerCost,
    decimal TotalPaid);

public record SalaryRecordDto(
    long Id,
    long SalaryPeriodId,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    int WorkingDays,
    int DaysWorked,
    int DaysAbsent,
    int LeaveDays,
    int SalaryType,
    decimal BasicSalary,
    decimal EarnedBasic,
    decimal OvertimeHours,
    decimal OvertimeRate,
    decimal OvertimeAmount,
    decimal TotalAllowances,
    decimal GrossSalary,
    decimal EpfBase,
    decimal EpfEmployeeAmount,
    decimal EpfEmployerAmount,
    decimal EtfEmployerAmount,
    decimal TotalDeductions,
    decimal NetSalary,
    decimal EmployerCost,
    decimal PaidAmount,
    decimal OutstandingAmount,
    string? Remarks,
    IReadOnlyList<SalaryRecordComponentDto> Components);

public record SalaryRecordComponentDto(
    long Id,
    long SalaryComponentId,
    string ComponentName,
    int ComponentType,
    string ComponentTypeName,
    decimal Amount,
    bool IsEpfLiable);

public record CalculateSalaryRequest(
    int Year,
    int Month,
    /// <summary>Empty runs the whole active payroll; a list restricts it to those employees.</summary>
    IReadOnlyList<long>? EmployeeIds);

public record AdjustSalaryRecordRequest(
    decimal OvertimeHours,
    IReadOnlyList<AdjustComponentEntry> Components,
    string? Remarks);

public record AdjustComponentEntry(long SalaryComponentId, decimal Amount);

public record SalaryPaymentRequest(
    DateOnly PayDate,
    decimal Amount,
    int Method,
    long? BankId,
    string? ReferenceNo,
    string? Remarks);

public record PaySalaryBatchRequest(
    DateOnly PayDate,
    int Method,
    long? BankId,
    string? ReferenceNo,
    /// <summary>Empty pays every outstanding record in the period.</summary>
    IReadOnlyList<long>? SalaryRecordIds);

public record HolidayDto(long Id, DateOnly HolidayDate, string Name, bool IsPaid);

public record SaveHolidayRequest(DateOnly HolidayDate, string Name, bool IsPaid);

/// <summary>Statutory rates, held in one place so a rate change is a single edit.</summary>
public record StatutoryRatesDto(
    decimal EpfEmployeeRate,
    decimal EpfEmployerRate,
    decimal EtfEmployerRate);
