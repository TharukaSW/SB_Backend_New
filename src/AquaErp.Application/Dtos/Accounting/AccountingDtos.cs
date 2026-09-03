using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Accounting;

public record ChartOfAccountDto(
    long Id,
    string AccountCode,
    string AccountName,
    int AccountType,
    string AccountTypeName,
    int NormalBalance,
    long? ParentId,
    int Level,
    bool IsPostable,
    bool IsControlAccount,
    bool IsActive,
    /// <summary>Balance as at today, so the tree doubles as a quick position check.</summary>
    decimal Balance,
    IReadOnlyList<ChartOfAccountDto> Children);

public record SaveChartOfAccountRequest(
    string AccountCode,
    string AccountName,
    int AccountType,
    int NormalBalance,
    long? ParentId,
    bool IsPostable,
    bool IsControlAccount,
    bool IsActive);

/// <summary>
/// One named posting slot and the account behind it. IsMapped is what the setup screen shows
/// in red, and what a document pre-check reports before anyone commits.
/// </summary>
public record GlMappingDto(
    long Id,
    int Slot,
    string SlotName,
    string SlotDisplayName,
    string? Description,
    long? AccountId,
    string? AccountCode,
    string? AccountName,
    bool IsMapped);

public record SaveGlMappingRequest(int Slot, long? AccountId);

public record SaveGlMappingsRequest(IReadOnlyList<SaveGlMappingRequest> Mappings);

/// <summary>Per transaction type readiness, so the administrator sees at a glance what can post.</summary>
public record GlReadinessDto(
    int TransactionType,
    string TransactionName,
    bool IsComplete,
    IReadOnlyList<string> MissingSlots);

public record FiscalPeriodDto(
    long Id,
    int Year,
    int Month,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    int Status,
    string StatusName,
    DateTime? ClosedOn,
    int JournalCount,
    decimal TotalDebit,
    decimal TotalCredit);

public record JournalEntryListDto(
    long Id,
    string JournalNo,
    DateOnly JournalDate,
    int? SourceTransactionType,
    string? SourceTransactionName,
    string? SourceDocumentNo,
    string? Narration,
    decimal TotalDebit,
    decimal TotalCredit,
    int Status,
    string StatusName,
    bool IsSystemGenerated);

public record JournalEntryDetailDto(
    long Id,
    string JournalNo,
    DateOnly JournalDate,
    long FiscalPeriodId,
    string PeriodName,
    int? SourceTransactionType,
    string? SourceTransactionName,
    long? SourceDocumentId,
    string? SourceDocumentNo,
    string? Narration,
    decimal TotalDebit,
    decimal TotalCredit,
    int Status,
    string StatusName,
    DateTime? PostedOn,
    long? ReversalOfJournalId,
    bool IsSystemGenerated,
    IReadOnlyList<JournalEntryLineDto> Lines);

public record JournalEntryLineDto(
    long Id,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountName,
    decimal Debit,
    decimal Credit,
    string? Description,
    long? ItemId,
    string? ItemName);

public record SaveJournalEntryRequest(
    DateOnly JournalDate,
    string? Narration,
    IReadOnlyList<SaveJournalEntryLineRequest> Lines);

public record SaveJournalEntryLineRequest(
    long AccountId,
    decimal Debit,
    decimal Credit,
    string? Description);

public class JournalQuery : DocumentQueryParameters
{
    public long? AccountId { get; set; }
    public int? SourceTransactionType { get; set; }
    /// <summary>Excludes journals raised automatically by documents, leaving manual vouchers.</summary>
    public bool? ManualOnly { get; set; }
}
