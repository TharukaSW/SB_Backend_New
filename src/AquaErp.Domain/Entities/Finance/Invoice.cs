using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Finance;

/// <summary>
/// Sales and purchase invoices share one table because the matching, ageing and settlement
/// logic is identical; only the sign of the GL posting and the counterparty differ.
/// </summary>
public class Invoice : SoftDeletableEntity
{
    public string InvoiceNo { get; set; } = null!;
    public InvoiceType InvoiceType { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }

    public PartyType PartyType { get; set; }
    public long PartyId { get; set; }
    public string PartyName { get; set; } = null!;

    /// <summary>Supplier invoice number as printed on the supplier document.</summary>
    public string? ExternalInvoiceNo { get; set; }
    /// <summary>Source document this invoice was raised from, a GRN or a dispatch.</summary>
    public TransactionTypeCode? SourceTransactionType { get; set; }
    public long? SourceDocumentId { get; set; }
    public string? SourceDocumentNo { get; set; }

    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetTotal { get; set; }
    public decimal PaidAmount { get; set; }

    /// <summary>Result of comparing invoice value against the receipt or dispatch it came from.</summary>
    public MatchStatus MatchStatus { get; set; } = MatchStatus.NotMatched;
    public decimal MatchVariance { get; set; }
    public string? MatchRemarks { get; set; }
    public long? MatchedBy { get; set; }
    public DateTime? MatchedOn { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public bool IsPosted { get; set; }
    public DateTime? PostedOn { get; set; }
    public long? JournalEntryId { get; set; }
    public string? Remarks { get; set; }

    public decimal OutstandingAmount => NetTotal - PaidAmount;

    public ICollection<InvoiceLine> Lines { get; set; } = [];
    public ICollection<PaymentAllocation> Allocations { get; set; } = [];

    public TransactionTypeCode TransactionType => InvoiceType == InvoiceType.Sales
        ? TransactionTypeCode.SalesInvoice
        : TransactionTypeCode.PurchaseInvoice;
}

public class InvoiceLine : BaseEntity
{
    public long InvoiceId { get; set; }
    public int LineNo { get; set; }
    public long? ItemId { get; set; }
    public string Description { get; set; } = null!;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }

    public Invoice Invoice { get; set; } = null!;
}
