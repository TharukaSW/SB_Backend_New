using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Finance;

/// <summary>
/// Money in or out. A payment may be allocated across several invoices, or left on account
/// when the customer pays before an invoice exists.
/// </summary>
public class Payment : SoftDeletableEntity
{
    public string PaymentNo { get; set; } = null!;
    public DateOnly PaymentDate { get; set; }
    /// <summary>True for money received, false for money paid out.</summary>
    public bool IsReceipt { get; set; }

    public PartyType PartyType { get; set; }
    public long PartyId { get; set; }
    public string PartyName { get; set; } = null!;

    public decimal Amount { get; set; }
    /// <summary>Portion not yet applied to an invoice. Sits on account until allocated.</summary>
    public decimal UnallocatedAmount { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
    public long? BankId { get; set; }
    public string? ReferenceNo { get; set; }
    public string? ChequeNo { get; set; }
    public DateOnly? ChequeDate { get; set; }
    public string? Remarks { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }

    public Bank? Bank { get; set; }
    public ICollection<PaymentAllocation> Allocations { get; set; } = [];

    public TransactionTypeCode TransactionType => IsReceipt
        ? TransactionTypeCode.Receipt
        : TransactionTypeCode.PaymentVoucher;
}

/// <summary>Links part of a payment to one invoice. The sum of allocations never exceeds the payment.</summary>
public class PaymentAllocation : BaseEntity
{
    public long PaymentId { get; set; }
    public long InvoiceId { get; set; }
    public decimal Amount { get; set; }

    public Payment Payment { get; set; } = null!;
    public Invoice Invoice { get; set; } = null!;
}
