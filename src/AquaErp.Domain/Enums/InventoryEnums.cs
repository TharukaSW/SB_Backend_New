namespace AquaErp.Domain.Enums;

/// <summary>
/// Why a stock ledger row exists. Every row in the ledger carries one of these plus the
/// source document, which is what makes the item movement report reconcilable.
/// </summary>
public enum StockMovementType
{
    GrnReceipt = 1,
    DirectGrnReceipt = 2,
    SupplierReturnOut = 3,
    DamageWriteOff = 4,
    ProductionConsumption = 5,
    ProductionOutput = 6,
    ProductionScrap = 7,
    SalesDispatch = 8,
    AdjustmentIn = 9,
    AdjustmentOut = 10,
    OpeningBalance = 11
}

public enum StockAdjustmentDirection
{
    In = 1,
    Out = 2
}

public enum InvoiceType
{
    Sales = 1,
    Purchase = 2
}

/// <summary>Three-way match state between PO, GRN and the supplier invoice.</summary>
public enum MatchStatus
{
    NotMatched = 0,
    Matched = 1,
    Mismatched = 2,
    Overridden = 3
}
