using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Hr;

/// <summary>
/// Staff master. Kept separate from the login so that a worker who never signs in still
/// has attendance and salary, and so a person keeps their history if their login changes.
/// </summary>
public class Employee : SoftDeletableEntity
{
    public string EmployeeCode { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Nic { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public DateOnly JoinedDate { get; set; }
    public DateOnly? ResignedDate { get; set; }

    public long? DepartmentId { get; set; }
    public long? DesignationId { get; set; }

    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    /// <summary>Used when SalaryType is Monthly. Also the base for percentage allowances.</summary>
    public decimal BasicSalary { get; set; }
    public decimal DailyRate { get; set; }
    public decimal HourlyRate { get; set; }
    /// <summary>Paid per overtime hour. Zero disables overtime pay for this employee.</summary>
    public decimal OvertimeRate { get; set; }

    /// <summary>Statutory contributions are only calculated when the employee is enrolled.</summary>
    public bool IsEpfEligible { get; set; } = true;
    public bool IsEtfEligible { get; set; } = true;
    public string? EpfNo { get; set; }

    public string? BankName { get; set; }
    public string? BankBranch { get; set; }
    public string? BankAccountNo { get; set; }

    public bool IsActive { get; set; } = true;

    public Department? Department { get; set; }
    public Designation? Designation { get; set; }
    public ICollection<EmployeeSalaryComponent> SalaryComponents { get; set; } = [];
}
