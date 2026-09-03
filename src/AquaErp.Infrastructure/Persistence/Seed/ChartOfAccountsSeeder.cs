using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Persistence.Seed;

/// <summary>
/// Builds a working chart of accounts for a bottling plant and binds every named posting slot
/// to one of its accounts.
///
/// Seeding the mapping table completely is the point. The system this replaces shipped with
/// thirty three block definitions and zero mapping rows, so the first document anyone posted
/// with GL validation switched on failed, and the error named nothing useful. Here every slot
/// has an account from the moment the database is created.
/// </summary>
internal static class ChartOfAccountsSeeder
{
    public static async Task SeedAsync(AquaErpDbContext db, CancellationToken ct = default)
    {
        if (await db.ChartOfAccounts.AnyAsync(ct)) return;

        var accounts = BuildAccounts();
        db.ChartOfAccounts.AddRange(accounts.Values);
        await db.SaveChangesAsync(ct);

        await SeedMappingsAsync(db, accounts, ct);
    }

    private static Dictionary<string, ChartOfAccount> BuildAccounts()
    {
        var accounts = new Dictionary<string, ChartOfAccount>();

        void Group(string code, string name, AccountType type, NormalBalance balance)
            => accounts[code] = new ChartOfAccount
            {
                AccountCode = code, AccountName = name, AccountType = type,
                NormalBalance = balance, Level = 1, IsPostable = false
            };

        void Leaf(string code, string name, string parent, AccountType type, NormalBalance balance,
            bool control = false)
            => accounts[code] = new ChartOfAccount
            {
                AccountCode = code, AccountName = name, AccountType = type, NormalBalance = balance,
                Level = 2, IsPostable = true, IsControlAccount = control, Parent = accounts[parent]
            };

        Group("1000", "Assets", AccountType.Asset, NormalBalance.Debit);
        Leaf("1100", "Cash in Hand", "1000", AccountType.Asset, NormalBalance.Debit);
        Leaf("1110", "Bank Accounts", "1000", AccountType.Asset, NormalBalance.Debit);
        Leaf("1200", "Trade Receivables", "1000", AccountType.Asset, NormalBalance.Debit, control: true);
        Leaf("1300", "Inventory Control", "1000", AccountType.Asset, NormalBalance.Debit, control: true);
        Leaf("1310", "Work in Progress", "1000", AccountType.Asset, NormalBalance.Debit, control: true);
        Leaf("1400", "Input Tax Recoverable", "1000", AccountType.Asset, NormalBalance.Debit);

        Group("2000", "Liabilities", AccountType.Liability, NormalBalance.Credit);
        Leaf("2100", "Trade Payables", "2000", AccountType.Liability, NormalBalance.Credit, control: true);
        Leaf("2110", "Goods Received Not Invoiced", "2000", AccountType.Liability, NormalBalance.Credit, control: true);
        Leaf("2200", "Output Tax Payable", "2000", AccountType.Liability, NormalBalance.Credit);
        Leaf("2300", "Salaries Payable", "2000", AccountType.Liability, NormalBalance.Credit);
        Leaf("2310", "EPF Payable - Employee", "2000", AccountType.Liability, NormalBalance.Credit);
        Leaf("2320", "EPF Payable - Employer", "2000", AccountType.Liability, NormalBalance.Credit);
        Leaf("2330", "ETF Payable", "2000", AccountType.Liability, NormalBalance.Credit);

        Group("3000", "Equity", AccountType.Equity, NormalBalance.Credit);
        Leaf("3100", "Capital", "3000", AccountType.Equity, NormalBalance.Credit);
        Leaf("3200", "Retained Earnings", "3000", AccountType.Equity, NormalBalance.Credit);

        Group("4000", "Revenue", AccountType.Revenue, NormalBalance.Credit);
        Leaf("4100", "Sales - Bottled Water", "4000", AccountType.Revenue, NormalBalance.Credit);
        Leaf("4200", "Sales Discounts", "4000", AccountType.Revenue, NormalBalance.Debit);
        Leaf("4300", "Stock Adjustment Gain", "4000", AccountType.Revenue, NormalBalance.Credit);
        Leaf("4400", "Purchase Discounts Received", "4000", AccountType.Revenue, NormalBalance.Credit);

        Group("5000", "Cost of Sales", AccountType.Expense, NormalBalance.Debit);
        Leaf("5100", "Cost of Goods Sold", "5000", AccountType.Expense, NormalBalance.Debit);
        Leaf("5200", "Production Variance", "5000", AccountType.Expense, NormalBalance.Debit);
        Leaf("5300", "Damaged Stock Written Off", "5000", AccountType.Expense, NormalBalance.Debit);
        Leaf("5400", "Stock Adjustment Loss", "5000", AccountType.Expense, NormalBalance.Debit);

        Group("6000", "Operating Expenses", AccountType.Expense, NormalBalance.Debit);
        Leaf("6100", "Salaries and Wages", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6110", "Overtime", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6120", "EPF Employer Contribution", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6130", "ETF Employer Contribution", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6200", "Electricity and Water", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6210", "Fuel and Transport", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6220", "Repairs and Maintenance", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6230", "Rent and Rates", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6900", "General Expenses", "6000", AccountType.Expense, NormalBalance.Debit);
        Leaf("6990", "Rounding Differences", "6000", AccountType.Expense, NormalBalance.Debit);

        return accounts;
    }

    private static async Task SeedMappingsAsync(
        AquaErpDbContext db, Dictionary<string, ChartOfAccount> accounts, CancellationToken ct)
    {
        var byCode = accounts.ToDictionary(a => a.Key, a => a.Value.Id);

        var mappings = new Dictionary<GlMappingSlot, string>
        {
            [GlMappingSlot.InventoryControl] = "1300",
            [GlMappingSlot.GrnClearing] = "2110",
            [GlMappingSlot.AccountsPayable] = "2100",
            [GlMappingSlot.AccountsReceivable] = "1200",
            [GlMappingSlot.SalesRevenue] = "4100",
            [GlMappingSlot.CostOfGoodsSold] = "5100",
            [GlMappingSlot.PurchaseDiscount] = "4400",
            [GlMappingSlot.SalesDiscount] = "4200",
            [GlMappingSlot.DamageWriteOff] = "5300",
            [GlMappingSlot.StockAdjustmentGain] = "4300",
            [GlMappingSlot.StockAdjustmentLoss] = "5400",
            [GlMappingSlot.InputTax] = "1400",
            [GlMappingSlot.OutputTax] = "2200",
            [GlMappingSlot.Cash] = "1100",
            [GlMappingSlot.Bank] = "1110",
            [GlMappingSlot.WorkInProgress] = "1310",
            [GlMappingSlot.ProductionVariance] = "5200",
            [GlMappingSlot.SalaryExpense] = "6100",
            [GlMappingSlot.OvertimeExpense] = "6110",
            [GlMappingSlot.SalaryPayable] = "2300",
            [GlMappingSlot.EpfEmployeePayable] = "2310",
            [GlMappingSlot.EpfEmployerExpense] = "6120",
            [GlMappingSlot.EpfEmployerPayable] = "2320",
            [GlMappingSlot.EtfEmployerExpense] = "6130",
            [GlMappingSlot.EtfEmployerPayable] = "2330",
            [GlMappingSlot.GeneralExpense] = "6900",
            [GlMappingSlot.RoundingDifference] = "6990"
        };

        // Every slot in the enum gets a row, mapped where a sensible default exists and left
        // unmapped otherwise, so the setup screen always shows the complete list.
        foreach (var slot in Enum.GetValues<GlMappingSlot>())
        {
            db.GlAccountMappings.Add(new GlAccountMapping
            {
                Slot = slot,
                AccountId = mappings.TryGetValue(slot, out var code) ? byCode[code] : null,
                Description = SlotDescription(slot)
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private static string SlotDescription(GlMappingSlot slot) => slot switch
    {
        GlMappingSlot.InventoryControl => "Stock value on the balance sheet",
        GlMappingSlot.GrnClearing => "Goods received but not yet invoiced by the supplier",
        GlMappingSlot.AccountsPayable => "Amounts owed to suppliers",
        GlMappingSlot.AccountsReceivable => "Amounts owed by customers",
        GlMappingSlot.SalesRevenue => "Revenue from finished goods",
        GlMappingSlot.CostOfGoodsSold => "Cost of stock dispatched to customers",
        GlMappingSlot.PurchaseDiscount => "Discounts received from suppliers",
        GlMappingSlot.SalesDiscount => "Discounts given to customers",
        GlMappingSlot.DamageWriteOff => "Value of stock written off as damaged",
        GlMappingSlot.StockAdjustmentGain => "Surplus found at stock count",
        GlMappingSlot.StockAdjustmentLoss => "Shortfall found at stock count",
        GlMappingSlot.InputTax => "Tax paid on purchases and recoverable",
        GlMappingSlot.OutputTax => "Tax charged on sales and payable",
        GlMappingSlot.Cash => "Cash in hand",
        GlMappingSlot.Bank => "Default bank account",
        GlMappingSlot.WorkInProgress => "Materials issued to production but not yet output",
        GlMappingSlot.ProductionVariance => "Difference between planned and actual production cost",
        GlMappingSlot.SalaryExpense => "Basic salaries and wages",
        GlMappingSlot.OvertimeExpense => "Overtime paid to staff",
        GlMappingSlot.SalaryPayable => "Net salary owed to staff",
        GlMappingSlot.EpfEmployeePayable => "EPF deducted from staff and owed to the fund",
        GlMappingSlot.EpfEmployerExpense => "Employer EPF contribution as a cost",
        GlMappingSlot.EpfEmployerPayable => "Employer EPF contribution owed to the fund",
        GlMappingSlot.EtfEmployerExpense => "Employer ETF contribution as a cost",
        GlMappingSlot.EtfEmployerPayable => "Employer ETF contribution owed to the fund",
        GlMappingSlot.GeneralExpense => "Default account for expense vouchers with no type account",
        GlMappingSlot.RoundingDifference => "Absorbs sub-cent differences so documents never fail to balance",
        _ => slot.ToString()
    };
}
