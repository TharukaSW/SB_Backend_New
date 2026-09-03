using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Accounting;

/// <summary>
/// A balanced double entry. Every source document that posts to the GL creates exactly
/// one of these inside the same database transaction as the document itself, so stock and
/// ledger can never drift apart.
/// </summary>
public class JournalEntry : AuditableEntity
{
    public string JournalNo { get; set; } = null!;
    public DateOnly JournalDate { get; set; }
    public long FiscalPeriodId { get; set; }

    /// <summary>Null for a manual journal voucher.</summary>
    public TransactionTypeCode? SourceTransactionType { get; set; }
    public long? SourceDocumentId { get; set; }
    public string? SourceDocumentNo { get; set; }

    public string? Narration { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public JournalStatus Status { get; set; } = JournalStatus.Draft;
    public DateTime? PostedOn { get; set; }
    public long? PostedBy { get; set; }

    /// <summary>Set on the reversing journal to point back at what it reverses.</summary>
    public long? ReversalOfJournalId { get; set; }
    public bool IsSystemGenerated { get; set; }

    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public JournalEntry? ReversalOfJournal { get; set; }
    public ICollection<JournalEntryLine> Lines { get; set; } = [];
}

public class JournalEntryLine : BaseEntity
{
    public long JournalEntryId { get; set; }
    public int LineNo { get; set; }
    public long AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Description { get; set; }

    /// <summary>Optional analysis dimensions so the P and L can be sliced without extra tables.</summary>
    public long? ItemId { get; set; }
    public PartyType? PartyType { get; set; }
    public long? PartyId { get; set; }

    public JournalEntry JournalEntry { get; set; } = null!;
    public ChartOfAccount Account { get; set; } = null!;
}
