using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Finance;

/// <summary>
/// Direct operating cost that never passes through inventory, such as electricity, fuel or
/// vehicle repair. The expense type carries the GL account so the profit and loss classifies
/// the voucher without any further mapping.
/// </summary>
public class Expense : SoftDeletableEntity
{
    public string ExpenseNo { get; set; } = null!;
    public DateOnly ExpenseDate { get; set; }
    public long ExpenseTypeId { get; set; }

    public string? PaidTo { get; set; }
    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetTotal { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
    public long? BankId { get; set; }
    public string? ReferenceNo { get; set; }
    public string? BillNo { get; set; }
    public string? Remarks { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateTime? SubmittedOn { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public long? ApprovedBy { get; set; }

    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }

    public ExpenseType ExpenseType { get; set; } = null!;
    public Bank? Bank { get; set; }

    public TransactionTypeCode TransactionType => TransactionTypeCode.Expense;
}
