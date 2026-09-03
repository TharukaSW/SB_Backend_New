using AquaErp.Domain.Entities.Finance;
using AquaErp.Domain.Entities.Hr;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.ToTable("Invoices");
        b.HasIndex(x => x.InvoiceNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.InvoiceDate);
        // Ageing reads every unsettled invoice for one party.
        b.HasIndex(x => new { x.InvoiceType, x.PartyType, x.PartyId, x.Status });
        b.Property(x => x.InvoiceNo).HasMaxLength(40);
        b.Property(x => x.ExternalInvoiceNo).HasMaxLength(60);
        b.Property(x => x.PartyName).HasMaxLength(200);
        b.Property(x => x.SourceDocumentNo).HasMaxLength(40);
        b.Property(x => x.MatchRemarks).HasMaxLength(500);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Ignore(x => x.OutstandingAmount);
        b.Ignore(x => x.TransactionType);

        b.HasMany(x => x.Lines).WithOne(x => x.Invoice)
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Allocations).WithOne(x => x.Invoice)
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InvoiceLineConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> b)
    {
        b.ToTable("InvoiceLines");
        b.Property(x => x.Description).HasMaxLength(300);
    }
}

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("Payments");
        b.HasIndex(x => x.PaymentNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.PaymentDate);
        b.HasIndex(x => new { x.PartyType, x.PartyId });
        b.Property(x => x.PaymentNo).HasMaxLength(40);
        b.Property(x => x.PartyName).HasMaxLength(200);
        b.Property(x => x.ReferenceNo).HasMaxLength(60);
        b.Property(x => x.ChequeNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Bank).WithMany()
            .HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Allocations).WithOne(x => x.Payment)
            .HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> b)
    {
        b.ToTable("PaymentAllocations");
        b.HasIndex(x => new { x.PaymentId, x.InvoiceId }).IsUnique();
    }
}

public sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> b)
    {
        b.ToTable("Expenses");
        b.HasIndex(x => x.ExpenseNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.ExpenseDate);
        b.HasIndex(x => x.ExpenseTypeId);
        b.Property(x => x.ExpenseNo).HasMaxLength(40);
        b.Property(x => x.PaidTo).HasMaxLength(200);
        b.Property(x => x.ReferenceNo).HasMaxLength(60);
        b.Property(x => x.BillNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.ExpenseType).WithMany()
            .HasForeignKey(x => x.ExpenseTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Bank).WithMany()
            .HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ToTable("Employees");
        b.HasIndex(x => x.EmployeeCode).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.FullName);
        b.Property(x => x.EmployeeCode).HasMaxLength(30);
        b.Property(x => x.FullName).HasMaxLength(150);
        b.Property(x => x.Nic).HasMaxLength(20);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(150);
        b.Property(x => x.EpfNo).HasMaxLength(30);
        b.Property(x => x.BankName).HasMaxLength(100);
        b.Property(x => x.BankBranch).HasMaxLength(100);
        b.Property(x => x.BankAccountNo).HasMaxLength(50);

        b.HasOne(x => x.Department).WithMany()
            .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Designation).WithMany()
            .HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.SalaryComponents).WithOne(x => x.Employee)
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AttendanceDailyConfiguration : IEntityTypeConfiguration<AttendanceDaily>
{
    public void Configure(EntityTypeBuilder<AttendanceDaily> b)
    {
        b.ToTable("AttendanceDaily");
        // One record per person per day is a hard rule; the salary run relies on it.
        b.HasIndex(x => new { x.EmployeeId, x.WorkDate }).IsUnique();
        b.HasIndex(x => x.WorkDate);
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.Ignore(x => x.PayableOvertimeHours);

        b.HasOne(x => x.Employee).WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class HolidayConfiguration : IEntityTypeConfiguration<Holiday>
{
    public void Configure(EntityTypeBuilder<Holiday> b)
    {
        b.ToTable("Holidays");
        b.HasIndex(x => x.HolidayDate).IsUnique();
        b.Property(x => x.Name).HasMaxLength(150);
    }
}

public sealed class SalaryComponentConfiguration : IEntityTypeConfiguration<SalaryComponent>
{
    public void Configure(EntityTypeBuilder<SalaryComponent> b)
    {
        b.ToTable("SalaryComponents");
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(150);
    }
}

public sealed class EmployeeSalaryComponentConfiguration : IEntityTypeConfiguration<EmployeeSalaryComponent>
{
    public void Configure(EntityTypeBuilder<EmployeeSalaryComponent> b)
    {
        b.ToTable("EmployeeSalaryComponents");
        b.HasIndex(x => new { x.EmployeeId, x.SalaryComponentId }).IsUnique();

        b.HasOne(x => x.SalaryComponent).WithMany()
            .HasForeignKey(x => x.SalaryComponentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalaryPeriodConfiguration : IEntityTypeConfiguration<SalaryPeriod>
{
    public void Configure(EntityTypeBuilder<SalaryPeriod> b)
    {
        b.ToTable("SalaryPeriods");
        b.HasIndex(x => new { x.Year, x.Month }).IsUnique();
        b.Ignore(x => x.TransactionType);

        b.HasMany(x => x.Records).WithOne(x => x.SalaryPeriod)
            .HasForeignKey(x => x.SalaryPeriodId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SalaryRecordConfiguration : IEntityTypeConfiguration<SalaryRecord>
{
    public void Configure(EntityTypeBuilder<SalaryRecord> b)
    {
        b.ToTable("SalaryRecords");
        b.HasIndex(x => new { x.SalaryPeriodId, x.EmployeeId }).IsUnique();
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.Ignore(x => x.OutstandingAmount);

        b.HasOne(x => x.Employee).WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Components).WithOne(x => x.SalaryRecord)
            .HasForeignKey(x => x.SalaryRecordId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Payments).WithOne(x => x.SalaryRecord)
            .HasForeignKey(x => x.SalaryRecordId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SalaryRecordComponentConfiguration : IEntityTypeConfiguration<SalaryRecordComponent>
{
    public void Configure(EntityTypeBuilder<SalaryRecordComponent> b)
    {
        b.ToTable("SalaryRecordComponents");
        b.Property(x => x.ComponentName).HasMaxLength(150);

        b.HasOne(x => x.SalaryComponent).WithMany()
            .HasForeignKey(x => x.SalaryComponentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalaryPaymentConfiguration : IEntityTypeConfiguration<SalaryPayment>
{
    public void Configure(EntityTypeBuilder<SalaryPayment> b)
    {
        b.ToTable("SalaryPayments");
        b.HasIndex(x => x.PaymentNo);
        b.HasIndex(x => x.PayDate);
        b.Property(x => x.PaymentNo).HasMaxLength(40);
        b.Property(x => x.ReferenceNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(500);
    }
}
