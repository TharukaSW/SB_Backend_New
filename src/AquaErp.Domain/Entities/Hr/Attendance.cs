using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Hr;

/// <summary>
/// One row per employee per day. Hours derived from the clock are held separately from
/// any manual overtime correction so an adjustment never destroys the recorded evidence,
/// and the salary run can show both figures side by side.
/// </summary>
public class AttendanceDaily : AuditableEntity
{
    public long EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }

    public DateTime? TimeIn { get; set; }
    public DateTime? TimeOut { get; set; }

    /// <summary>Hours between clock in and clock out, capped at the standard working day.</summary>
    public decimal WorkedHours { get; set; }
    /// <summary>Hours beyond the standard working day, calculated from the clock.</summary>
    public decimal SystemOvertimeHours { get; set; }
    /// <summary>Supervisor correction. When greater than zero it replaces the system figure for pay.</summary>
    public decimal ManualOvertimeHours { get; set; }

    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;
    public string? Remarks { get; set; }
    public long? RecordedBy { get; set; }

    /// <summary>Overtime hours actually paid: the manual correction when present, otherwise the clock figure.</summary>
    public decimal PayableOvertimeHours => ManualOvertimeHours > 0 ? ManualOvertimeHours : SystemOvertimeHours;

    public Employee Employee { get; set; } = null!;
}

/// <summary>A non working day, so absence on that date is not counted against the employee.</summary>
public class Holiday : AuditableEntity
{
    public DateOnly HolidayDate { get; set; }
    public string Name { get; set; } = null!;
    public bool IsPaid { get; set; } = true;
}
