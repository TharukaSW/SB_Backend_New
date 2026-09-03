using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Persistence.Seed;

/// <summary>
/// Defines every page in the system.
///
/// This is the single source of truth for the sidebar, the route guards and the access setup
/// matrix. Adding a page means adding a row here and an Angular route with the same code; the
/// menu, the permission screen and the guard all pick it up with no further wiring.
///
/// The seeder is additive on purpose. It runs on every startup and inserts only forms that are
/// missing, so a new release gains its pages without disturbing privileges already granted.
/// </summary>
internal static class MenuSeeder
{
    private sealed record FormDef(
        string Code, string Name, string Route, string Icon, int Sort,
        TransactionTypeCode? Transaction = null);

    private sealed record ModuleDef(string Code, string Name, string Icon, int Sort, FormDef[] Forms);

    private static readonly ModuleDef[] Modules =
    [
        new("DASHBOARD", "Overview", "dashboard", 1,
        [
            new("DASHBOARD", "Dashboard", "/dashboard", "dashboard", 1),
            new("APPROVAL_INBOX", "My Approvals", "/approvals", "how_to_reg", 2)
        ]),

        new("MASTERS", "Master Files", "folder_shared", 2,
        [
            new("ITEM", "Items", "/masters/items", "inventory_2", 1),
            new("SUPPLIER", "Suppliers", "/masters/suppliers", "local_shipping", 2),
            new("CUSTOMER", "Customers", "/masters/customers", "groups", 3),
            new("EMPLOYEE", "Staff", "/masters/employees", "badge", 4),
            new("ITEM_CATEGORY", "Item Categories", "/masters/item-categories", "category", 5),
            new("UNIT", "Units of Measure", "/masters/units", "straighten", 6),
            new("DEPARTMENT", "Departments", "/masters/departments", "account_tree", 7),
            new("DESIGNATION", "Designations", "/masters/designations", "work", 8),
            new("PAYMENT_TERM", "Payment Terms", "/masters/payment-terms", "schedule", 9),
            new("TAX_CODE", "Tax Codes", "/masters/tax-codes", "percent", 10),
            new("DAMAGE_REASON", "Damage Reasons", "/masters/damage-reasons", "report_problem", 11),
            new("ADJUSTMENT_REASON", "Adjustment Reasons", "/masters/adjustment-reasons", "tune", 12),
            new("EXPENSE_TYPE", "Expense Types", "/masters/expense-types", "receipt", 13),
            new("BANK", "Banks", "/masters/banks", "account_balance", 14)
        ]),

        new("PROCUREMENT", "Procurement", "shopping_cart", 3,
        [
            new("PURCHASE_ORDER", "Purchase Orders", "/procurement/purchase-orders", "request_quote", 1,
                TransactionTypeCode.PurchaseOrder),
            new("DIRECT_PO", "Direct Purchase Orders", "/procurement/direct-purchase-orders", "bolt", 2,
                TransactionTypeCode.DirectPurchaseOrder),
            new("GRN", "Goods Received Notes", "/procurement/grns", "call_received", 3,
                TransactionTypeCode.Grn),
            new("DIRECT_GRN", "Direct GRN", "/procurement/direct-grns", "move_to_inbox", 4,
                TransactionTypeCode.DirectGrn),
            new("SUPPLIER_RETURN", "Supplier Returns", "/procurement/supplier-returns", "assignment_return", 5,
                TransactionTypeCode.SupplierReturn),
            new("DAMAGE_NOTE", "Damage Notes", "/procurement/damage-notes", "dangerous", 6,
                TransactionTypeCode.DamageNote)
        ]),

        new("INVENTORY", "Inventory", "inventory", 4,
        [
            new("STOCK_BALANCE", "Stock Balances", "/inventory/balances", "widgets", 1),
            new("STOCK_LEDGER", "Stock Ledger", "/inventory/ledger", "receipt_long", 2),
            new("STOCK_ADJUSTMENT", "Stock Adjustments", "/inventory/adjustments", "tune", 3,
                TransactionTypeCode.StockAdjustment)
        ]),

        new("PRODUCTION", "Production", "factory", 5,
        [
            new("BOM", "Bills of Material", "/production/bom", "account_tree", 1),
            new("PRODUCTION_ORDER", "Production Orders", "/production/orders", "precision_manufacturing", 2,
                TransactionTypeCode.Production)
        ]),

        new("SALES", "Sales", "point_of_sale", 6,
        [
            new("SALES_ORDER", "Sales Orders", "/sales/orders", "shopping_bag", 1,
                TransactionTypeCode.SalesOrder),
            new("DISPATCH", "Dispatches", "/sales/dispatches", "local_shipping", 2,
                TransactionTypeCode.Dispatch)
        ]),

        new("FINANCE", "Finance", "payments", 7,
        [
            new("INVOICE", "Invoices", "/finance/invoices", "receipt_long", 1),
            new("PAYMENT", "Payments and Receipts", "/finance/payments", "payments", 2),
            new("EXPENSE", "Expenses", "/finance/expenses", "credit_card", 3,
                TransactionTypeCode.Expense)
        ]),

        new("HR", "Human Resources", "groups", 8,
        [
            new("ATTENDANCE", "Attendance", "/hr/attendance", "how_to_reg", 1),
            new("ATTENDANCE_REGISTER", "Attendance Register", "/hr/attendance-register", "event_note", 2),
            new("SALARY_COMPONENT", "Salary Components", "/hr/salary-components", "tune", 3),
            new("SALARY_RUN", "Salary Processing", "/hr/salary", "account_balance_wallet", 4,
                TransactionTypeCode.SalaryRun),
            new("HOLIDAY", "Holidays", "/hr/holidays", "event", 5)
        ]),

        new("ACCOUNTING", "Accounting", "account_balance", 9,
        [
            new("CHART_OF_ACCOUNTS", "Chart of Accounts", "/accounting/chart-of-accounts", "list_alt", 1),
            new("GL_MAPPING", "GL Account Mapping", "/accounting/gl-mapping", "link", 2),
            new("JOURNAL", "Journal Entries", "/accounting/journals", "menu_book", 3,
                TransactionTypeCode.JournalVoucher),
            new("FISCAL_PERIOD", "Fiscal Periods", "/accounting/fiscal-periods", "calendar_month", 4)
        ]),

        new("REPORTS", "Reports", "assessment", 10,
        [
            new("RPT_PROFIT_LOSS", "Profit and Loss", "/reports/profit-loss", "trending_up", 1),
            new("RPT_TRIAL_BALANCE", "Trial Balance", "/reports/trial-balance", "balance", 2),
            new("RPT_ITEM_MOVEMENT", "Item Movement", "/reports/item-movement", "swap_horiz", 3),
            new("RPT_PO_GRN_SUMMARY", "PO and GRN Summary", "/reports/po-grn-summary", "summarize", 4),
            new("RPT_SALARY_SUMMARY", "Salary Details Summary", "/reports/salary-summary", "payments", 5),
            new("RPT_STOCK_VALUATION", "Stock Valuation", "/reports/stock-valuation", "inventory", 6)
        ]),

        new("SECURITY", "Administration", "admin_panel_settings", 11,
        [
            new("USER", "Users", "/admin/users", "person", 1),
            new("USER_GROUP", "Access Levels", "/admin/user-groups", "shield", 2),
            new("FORM_ACCESS", "Page Access Setup", "/admin/page-access", "lock", 3),
            new("APPROVAL_LEVEL", "Approval Levels", "/admin/approval-levels", "layers", 4),
            new("APPROVAL_SETUP", "Transaction Approvals", "/admin/approval-setup", "rule", 5),
            new("COMPANY", "Company Settings", "/admin/company", "business", 6),
            new("DOC_NUMBERING", "Document Numbering", "/admin/document-numbering", "tag", 7),
            new("ACTIVITY_LOG", "Activity Log", "/admin/activity-log", "history", 8)
        ])
    ];

    public static async Task SeedAsync(AquaErpDbContext db, CancellationToken ct = default)
    {
        var existingModules = await db.SystemModules.ToDictionaryAsync(m => m.Code, ct);
        var existingForms = await db.SystemForms.Select(f => f.Code).ToListAsync(ct);
        var knownForms = existingForms.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var newForms = new List<SystemForm>();

        foreach (var module in Modules)
        {
            if (!existingModules.TryGetValue(module.Code, out var entity))
            {
                entity = new SystemModule
                {
                    Code = module.Code, Name = module.Name, Icon = module.Icon, SortOrder = module.Sort
                };
                db.SystemModules.Add(entity);
                await db.SaveChangesAsync(ct);
                existingModules[module.Code] = entity;
            }

            foreach (var form in module.Forms.Where(f => !knownForms.Contains(f.Code)))
            {
                newForms.Add(new SystemForm
                {
                    ModuleId = entity.Id,
                    Code = form.Code,
                    Name = form.Name,
                    Route = form.Route,
                    Icon = form.Icon,
                    SortOrder = form.Sort,
                    IsTransaction = form.Transaction is not null,
                    TransactionType = form.Transaction,
                    IsEnabled = true,
                    IsActive = true
                });
            }
        }

        if (newForms.Count > 0)
        {
            db.SystemForms.AddRange(newForms);
            await db.SaveChangesAsync(ct);
        }
    }
}
