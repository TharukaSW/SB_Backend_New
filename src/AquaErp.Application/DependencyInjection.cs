using AquaErp.Application.Services.Accounting;
using AquaErp.Application.Services.Finance;
using AquaErp.Application.Services.Hr;
using AquaErp.Application.Services.Inventory;
using AquaErp.Application.Services.Masters;
using AquaErp.Application.Services.Procurement;
using AquaErp.Application.Services.Production;
using AquaErp.Application.Services.Sales;
using AquaErp.Application.Services.Reports;
using AquaErp.Application.Services.Security;
using Microsoft.Extensions.DependencyInjection;

namespace AquaErp.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers every application service. All are scoped because they share the request
    /// scoped DbContext and the request scoped caller identity.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Security and access control
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IAccessControlService, AccessControlService>();
        services.AddScoped<IApprovalSetupService, ApprovalSetupService>();
        services.AddScoped<IActivityLogService, ActivityLogService>();

        // Master files
        services.AddScoped<IItemService, ItemService>();
        services.AddScoped<ISupplierService, SupplierService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<ICompanyService, CompanyService>();

        // Procurement
        services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
        services.AddScoped<IGrnService, GrnService>();
        services.AddScoped<ISupplierReturnService, SupplierReturnService>();
        services.AddScoped<IDamageNoteService, DamageNoteService>();

        // Inventory
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IStockAdjustmentService, StockAdjustmentService>();

        // Accounting
        services.AddScoped<IChartOfAccountService, ChartOfAccountService>();
        services.AddScoped<IGlMappingService, GlMappingService>();
        services.AddScoped<IFiscalPeriodService, FiscalPeriodService>();
        services.AddScoped<IJournalService, JournalService>();

        // Human resources
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<ISalaryService, SalaryService>();
        services.AddScoped<ISalaryComponentService, SalaryComponentService>();
        services.AddScoped<IHolidayService, HolidayService>();

        // Sales
        services.AddScoped<ISalesOrderService, SalesOrderService>();
        services.AddScoped<IDispatchService, DispatchService>();

        // Production
        services.AddScoped<IBomService, BomService>();
        services.AddScoped<IProductionService, ProductionOrderService>();

        // Finance
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IExpenseService, ExpenseService>();

        // Reports
        services.AddScoped<IFinancialReportService, FinancialReportService>();
        services.AddScoped<IOperationalReportService, OperationalReportService>();
        services.AddScoped<IHrReportService, HrReportService>();
        services.AddScoped<IDashboardService, DashboardService>();

        return services;
    }
}
