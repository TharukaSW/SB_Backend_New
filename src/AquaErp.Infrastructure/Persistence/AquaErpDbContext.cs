using System.Linq.Expressions;
using System.Reflection;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Entities.Finance;
using AquaErp.Domain.Entities.Hr;
using AquaErp.Domain.Entities.Inventory;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Entities.Procurement;
using AquaErp.Domain.Entities.Production;
using AquaErp.Domain.Entities.Sales;
using AquaErp.Domain.Entities.Security;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Persistence;

public partial class AquaErpDbContext(DbContextOptions<AquaErpDbContext> options) : DbContext(options)
{
    // Security and access control
    public DbSet<SystemModule> SystemModules => Set<SystemModule>();
    public DbSet<SystemForm> SystemForms => Set<SystemForm>();
    public DbSet<UserGroup> UserGroups => Set<UserGroup>();
    public DbSet<GroupFormPrivilege> GroupFormPrivileges => Set<GroupFormPrivilege>();
    public DbSet<UserFormPrivilege> UserFormPrivileges => Set<UserFormPrivilege>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<ApprovalLevel> ApprovalLevels => Set<ApprovalLevel>();
    public DbSet<TransactionApprovalSetup> TransactionApprovalSetups => Set<TransactionApprovalSetup>();
    public DbSet<UserApprovalLevel> UserApprovalLevels => Set<UserApprovalLevel>();
    public DbSet<ApprovalLog> ApprovalLogs => Set<ApprovalLog>();

    // Masters
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Designation> Designations => Set<Designation>();
    public DbSet<PaymentTerm> PaymentTerms => Set<PaymentTerm>();
    public DbSet<TaxCode> TaxCodes => Set<TaxCode>();
    public DbSet<DamageReason> DamageReasons => Set<DamageReason>();
    public DbSet<AdjustmentReason> AdjustmentReasons => Set<AdjustmentReason>();
    public DbSet<ExpenseType> ExpenseTypes => Set<ExpenseType>();
    public DbSet<Bank> Banks => Set<Bank>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierItemPrice> SupplierItemPrices => Set<SupplierItemPrice>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerItemPrice> CustomerItemPrices => Set<CustomerItemPrice>();
    public DbSet<DocumentNumberSetup> DocumentNumberSetups => Set<DocumentNumberSetup>();

    // Accounting
    public DbSet<ChartOfAccount> ChartOfAccounts => Set<ChartOfAccount>();
    public DbSet<GlAccountMapping> GlAccountMappings => Set<GlAccountMapping>();
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();

    // Procurement
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Grn> Grns => Set<Grn>();
    public DbSet<GrnLine> GrnLines => Set<GrnLine>();
    public DbSet<SupplierReturn> SupplierReturns => Set<SupplierReturn>();
    public DbSet<SupplierReturnLine> SupplierReturnLines => Set<SupplierReturnLine>();
    public DbSet<DamageNote> DamageNotes => Set<DamageNote>();
    public DbSet<DamageNoteLine> DamageNoteLines => Set<DamageNoteLine>();

    // Inventory
    public DbSet<StockLedger> StockLedgers => Set<StockLedger>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockAdjustmentLine> StockAdjustmentLines => Set<StockAdjustmentLine>();

    // Sales
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Dispatch> Dispatches => Set<Dispatch>();
    public DbSet<DispatchLine> DispatchLines => Set<DispatchLine>();

    // Production
    public DbSet<BillOfMaterial> BillOfMaterials => Set<BillOfMaterial>();
    public DbSet<BillOfMaterialLine> BillOfMaterialLines => Set<BillOfMaterialLine>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionConsumption> ProductionConsumptions => Set<ProductionConsumption>();

    // Finance
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<Expense> Expenses => Set<Expense>();

    // HR
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<AttendanceDaily> AttendanceDaily => Set<AttendanceDaily>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<SalaryComponent> SalaryComponents => Set<SalaryComponent>();
    public DbSet<EmployeeSalaryComponent> EmployeeSalaryComponents => Set<EmployeeSalaryComponent>();
    public DbSet<SalaryPeriod> SalaryPeriods => Set<SalaryPeriod>();
    public DbSet<SalaryRecord> SalaryRecords => Set<SalaryRecord>();
    public DbSet<SalaryRecordComponent> SalaryRecordComponents => Set<SalaryRecordComponent>();
    public DbSet<SalaryPayment> SalaryPayments => Set<SalaryPayment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        ApplyConventions(builder);
        ApplySoftDeleteFilters(builder);
    }

    /// <summary>
    /// Conventions applied to every entity so individual configurations stay short and
    /// nobody has to remember to set precision on a new money column.
    /// </summary>
    private static void ApplyConventions(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                // Quantities carry litres to three places and money to two. One wide type
                // covers both and removes a per-column decision every time a field is added.
                if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                {
                    property.SetColumnType("decimal(18,4)");
                }

                if (property.ClrType == typeof(string) && property.GetMaxLength() is null)
                {
                    property.SetMaxLength(256);
                }
            }

            // Restrict by default. Cascade is opted into explicitly, parent to child only.
            foreach (var fk in entity.GetForeignKeys()
                         .Where(f => !f.IsOwnership && f.DeleteBehavior == DeleteBehavior.Cascade))
            {
                fk.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }

    /// <summary>Soft deleted rows disappear from every query unless a caller opts out with IgnoreQueryFilters.</summary>
    private static void ApplySoftDeleteFilters(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes()
                     .Where(e => typeof(SoftDeletableEntity).IsAssignableFrom(e.ClrType)))
        {
            var parameter = Expression.Parameter(entity.ClrType, "e");
            var property = Expression.Property(parameter, nameof(SoftDeletableEntity.IsDeleted));
            var filter = Expression.Lambda(Expression.Not(property), parameter);
            entity.SetQueryFilter(filter);
        }
    }
}
