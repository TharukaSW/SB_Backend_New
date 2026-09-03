namespace AquaErp.Domain.Enums;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

/// <summary>Which side increases the account. Drives P&L sign and trial balance presentation.</summary>
public enum NormalBalance
{
    Debit = 1,
    Credit = 2
}

public enum FiscalPeriodStatus
{
    Open = 1,
    Closed = 2,
    Locked = 3
}

public enum JournalStatus
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

/// <summary>
/// Named GL mapping slots. Every posting rule resolves through one of these, so a missing
/// mapping is reported as a specific slot name rather than an opaque "invalid GL mapping".
/// </summary>
public enum GlMappingSlot
{
    InventoryControl = 1,
    GrnClearing = 2,
    AccountsPayable = 3,
    AccountsReceivable = 4,
    SalesRevenue = 5,
    CostOfGoodsSold = 6,
    PurchaseDiscount = 7,
    SalesDiscount = 8,
    DamageWriteOff = 9,
    StockAdjustmentGain = 10,
    StockAdjustmentLoss = 11,
    InputTax = 12,
    OutputTax = 13,
    Cash = 14,
    Bank = 15,
    WorkInProgress = 16,
    ProductionVariance = 17,
    SalaryExpense = 18,
    OvertimeExpense = 19,
    SalaryPayable = 20,
    EpfEmployeePayable = 21,
    EpfEmployerExpense = 22,
    EpfEmployerPayable = 23,
    EtfEmployerExpense = 24,
    EtfEmployerPayable = 25,
    GeneralExpense = 26,
    RoundingDifference = 27
}
