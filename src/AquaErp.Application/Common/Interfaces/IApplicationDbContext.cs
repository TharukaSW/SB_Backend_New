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
using Microsoft.EntityFrameworkCore.Storage;

namespace AquaErp.Application.Common.Interfaces;

/// <summary>
/// The persistence surface the application layer is allowed to touch.
///
/// A repository per entity was tried in the system this replaces and produced eighty-odd
/// near-identical classes that still could not express a join. Exposing the sets directly and
/// keeping the provider behind this interface gives the same testability with far less to
/// maintain, while still preventing the application layer from depending on SQL Server.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<SystemModule> SystemModules { get; }
    DbSet<SystemForm> SystemForms { get; }
    DbSet<UserGroup> UserGroups { get; }
    DbSet<GroupFormPrivilege> GroupFormPrivileges { get; }
    DbSet<UserFormPrivilege> UserFormPrivileges { get; }
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<ActivityLog> ActivityLogs { get; }
    DbSet<ApprovalLevel> ApprovalLevels { get; }
    DbSet<TransactionApprovalSetup> TransactionApprovalSetups { get; }
    DbSet<UserApprovalLevel> UserApprovalLevels { get; }
    DbSet<ApprovalLog> ApprovalLogs { get; }

    DbSet<Company> Companies { get; }
    DbSet<Unit> Units { get; }
    DbSet<ItemCategory> ItemCategories { get; }
    DbSet<Department> Departments { get; }
    DbSet<Designation> Designations { get; }
    DbSet<PaymentTerm> PaymentTerms { get; }
    DbSet<TaxCode> TaxCodes { get; }
    DbSet<DamageReason> DamageReasons { get; }
    DbSet<AdjustmentReason> AdjustmentReasons { get; }
    DbSet<ExpenseType> ExpenseTypes { get; }
    DbSet<Bank> Banks { get; }
    DbSet<Item> Items { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<SupplierItemPrice> SupplierItemPrices { get; }
    DbSet<Customer> Customers { get; }
    DbSet<CustomerItemPrice> CustomerItemPrices { get; }
    DbSet<DocumentNumberSetup> DocumentNumberSetups { get; }

    DbSet<ChartOfAccount> ChartOfAccounts { get; }
    DbSet<GlAccountMapping> GlAccountMappings { get; }
    DbSet<FiscalPeriod> FiscalPeriods { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<JournalEntryLine> JournalEntryLines { get; }

    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; }
    DbSet<Grn> Grns { get; }
    DbSet<GrnLine> GrnLines { get; }
    DbSet<SupplierReturn> SupplierReturns { get; }
    DbSet<SupplierReturnLine> SupplierReturnLines { get; }
    DbSet<DamageNote> DamageNotes { get; }
    DbSet<DamageNoteLine> DamageNoteLines { get; }

    DbSet<StockLedger> StockLedgers { get; }
    DbSet<StockBalance> StockBalances { get; }
    DbSet<StockAdjustment> StockAdjustments { get; }
    DbSet<StockAdjustmentLine> StockAdjustmentLines { get; }

    DbSet<SalesOrder> SalesOrders { get; }
    DbSet<SalesOrderLine> SalesOrderLines { get; }
    DbSet<Dispatch> Dispatches { get; }
    DbSet<DispatchLine> DispatchLines { get; }

    DbSet<BillOfMaterial> BillOfMaterials { get; }
    DbSet<BillOfMaterialLine> BillOfMaterialLines { get; }
    DbSet<ProductionOrder> ProductionOrders { get; }
    DbSet<ProductionConsumption> ProductionConsumptions { get; }

    DbSet<Invoice> Invoices { get; }
    DbSet<InvoiceLine> InvoiceLines { get; }
    DbSet<Payment> Payments { get; }
    DbSet<PaymentAllocation> PaymentAllocations { get; }
    DbSet<Expense> Expenses { get; }

    DbSet<Employee> Employees { get; }
    DbSet<AttendanceDaily> AttendanceDaily { get; }
    DbSet<Holiday> Holidays { get; }
    DbSet<SalaryComponent> SalaryComponents { get; }
    DbSet<EmployeeSalaryComponent> EmployeeSalaryComponents { get; }
    DbSet<SalaryPeriod> SalaryPeriods { get; }
    DbSet<SalaryRecord> SalaryRecords { get; }
    DbSet<SalaryRecordComponent> SalaryRecordComponents { get; }
    DbSet<SalaryPayment> SalaryPayments { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Opens an explicit transaction. Every posting path uses one so the document, its stock
    /// movements and its journal entry commit as a single unit or not at all.
    /// </summary>
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);

    /// <summary>True when a transaction is already open, so nested calls do not start a second.</summary>
    bool HasActiveTransaction { get; }
}
