namespace AquaErp.Domain.Enums;

/// <summary>
/// Stable code for every transactional document in the system. The integer value is
/// persisted and is the key that approval setup, GL mapping and document numbering
/// all hang off, so values must never be reused or renumbered.
/// </summary>
public enum TransactionTypeCode
{
    PurchaseOrder = 1,
    DirectPurchaseOrder = 2,
    Grn = 3,
    DirectGrn = 4,
    SupplierReturn = 5,
    DamageNote = 6,
    StockAdjustment = 7,
    SalesOrder = 8,
    Dispatch = 9,
    Production = 10,
    SalesInvoice = 11,
    PurchaseInvoice = 12,
    Receipt = 13,
    PaymentVoucher = 14,
    Expense = 15,
    SalaryRun = 16,
    JournalVoucher = 17
}

/// <summary>Lifecycle shared by every approvable document.</summary>
public enum DocumentStatus
{
    Draft = 0,
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3,
    PartiallyReceived = 4,
    Completed = 5,
    Cancelled = 6,
    Closed = 7
}

public enum ApprovalAction
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Skipped = 3
}
