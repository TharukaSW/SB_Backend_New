using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Hr;

/// <summary>
/// A named allowance or deduction that can be attached to employees and is copied onto each
/// salary record when the run is calculated, so historic payslips never change retroactively.
/// </summary>
public class SalaryComponent : AuditableEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public SalaryComponentType ComponentType { get; set; }
    public SalaryCalculationType CalculationType { get; set; } = SalaryCalculationType.FixedAmount;
    /// <summary>Fixed amount, or the percentage when the calculation type is percentage based.</summary>
    public decimal DefaultValue { get; set; }
    /// <summary>Included in the base that statutory contributions are calculated on.</summary>
    public bool IsEpfLiable { get; set; }
    /// <summary>Included in gross pay. False for reimbursements that are paid but not earned.</summary>
    public bool AffectsGross { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>Assigns a component to an employee with an optional value override.</summary>
public class EmployeeSalaryComponent : AuditableEntity
{
    public long EmployeeId { get; set; }
    public long SalaryComponentId { get; set; }
    public decimal Value { get; set; }
    public bool IsActive { get; set; } = true;

    public Employee Employee { get; set; } = null!;
    public SalaryComponent SalaryComponent { get; set; } = null!;
}

/// <summary>A payroll month. Closing it freezes the records and blocks recalculation.</summary>
public class SalaryPeriod : AuditableEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;

    public DateTime? CalculatedOn { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTime? ClosedOn { get; set; }
    public long? ClosedBy { get; set; }

    public bool IsPosted { get; set; }
    public long? JournalEntryId { get; set; }

    public ICollection<SalaryRecord> Records { get; set; } = [];

    public TransactionTypeCode TransactionType => TransactionTypeCode.SalaryRun;
}

/// <summary>
/// One employee payslip for one period. Every figure is stored rather than derived so the
/// payslip can be reprinted years later even if rates and components have since changed.
/// </summary>
public class SalaryRecord : AuditableEntity
{
    public long SalaryPeriodId { get; set; }
    public long EmployeeId { get; set; }

    public int WorkingDays { get; set; }
    public int DaysWorked { get; set; }
    public int DaysAbsent { get; set; }
    public int LeaveDays { get; set; }

    public SalaryType SalaryType { get; set; }
    public decimal BasicSalary { get; set; }
    /// <summary>Basic after proration for unpaid absence, or daily rate multiplied by days worked.</summary>
    public decimal EarnedBasic { get; set; }

    public decimal OvertimeHours { get; set; }
    public decimal OvertimeRate { get; set; }
    public decimal OvertimeAmount { get; set; }

    public decimal TotalAllowances { get; set; }
    public decimal GrossSalary { get; set; }

    /// <summary>Gross restricted to components flagged as liable, which is what EPF is charged on.</summary>
    public decimal EpfBase { get; set; }
    public decimal EpfEmployeeRate { get; set; }
    public decimal EpfEmployeeAmount { get; set; }
    public decimal EpfEmployerRate { get; set; }
    public decimal EpfEmployerAmount { get; set; }
    public decimal EtfEmployerRate { get; set; }
    public decimal EtfEmployerAmount { get; set; }

    public decimal TotalDeductions { get; set; }
    public decimal NetSalary { get; set; }
    /// <summary>Gross plus employer contributions. The true payroll cost carried to the profit and loss.</summary>
    public decimal EmployerCost { get; set; }

    public decimal PaidAmount { get; set; }
    public string? Remarks { get; set; }

    public decimal OutstandingAmount => NetSalary - PaidAmount;

    public SalaryPeriod SalaryPeriod { get; set; } = null!;
    public Employee Employee { get; set; } = null!;
    public ICollection<SalaryRecordComponent> Components { get; set; } = [];
    public ICollection<SalaryPayment> Payments { get; set; } = [];
}

/// <summary>Snapshot of one allowance or deduction as applied to one payslip.</summary>
public class SalaryRecordComponent : BaseEntity
{
    public long SalaryRecordId { get; set; }
    public long SalaryComponentId { get; set; }
    public string ComponentName { get; set; } = null!;
    public SalaryComponentType ComponentType { get; set; }
    public decimal Amount { get; set; }
    public bool IsEpfLiable { get; set; }

    public SalaryRecord SalaryRecord { get; set; } = null!;
    public SalaryComponent SalaryComponent { get; set; } = null!;
}

public class SalaryPayment : AuditableEntity
{
    public long SalaryRecordId { get; set; }
    public string PaymentNo { get; set; } = null!;
    public DateOnly PayDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
    public string? ReferenceNo { get; set; }
    public long? BankId { get; set; }
    public string? Remarks { get; set; }

    public bool IsPosted { get; set; }
    public long? JournalEntryId { get; set; }

    public SalaryRecord SalaryRecord { get; set; } = null!;
}
