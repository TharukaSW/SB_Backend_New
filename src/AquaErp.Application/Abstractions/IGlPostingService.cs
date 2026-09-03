using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Enums;

namespace AquaErp.Application.Abstractions;

/// <summary>One side of a journal, expressed before the accounts have been resolved.</summary>
public sealed record PostingLine(
    GlMappingSlot Slot,
    decimal Debit,
    decimal Credit,
    string? Description = null,
    long? ItemId = null,
    PartyType? PartyType = null,
    long? PartyId = null,
    /// <summary>Overrides slot resolution when the account is already known, for example an expense type account.</summary>
    long? ExplicitAccountId = null);

/// <summary>A complete journal request from a source document.</summary>
public sealed record PostingRequest(
    TransactionTypeCode TransactionType,
    long DocumentId,
    string DocumentNo,
    DateOnly DocumentDate,
    string Narration,
    IReadOnlyList<PostingLine> Lines);

/// <summary>Outcome of checking that every slot a document needs resolves to a real account.</summary>
public sealed record GlMappingCheckResult(bool IsComplete, IReadOnlyList<string> MissingSlots);

/// <summary>
/// Turns source documents into balanced journal entries.
///
/// The legacy system discovered missing mappings only at save time, deep inside a stored
/// procedure, and reported them as an untyped string. Here <see cref="CheckMappingAsync"/>
/// is callable from the UI before the user commits, and a failure at post time names the
/// exact slots that are unmapped.
/// </summary>
public interface IGlPostingService
{
    /// <summary>Verifies up front that a transaction type has every mapping it will need.</summary>
    Task<GlMappingCheckResult> CheckMappingAsync(TransactionTypeCode type, CancellationToken ct = default);

    /// <summary>
    /// Creates and posts the journal for a document. Runs inside the caller transaction so the
    /// document and its ledger entry commit or roll back together. Returns the journal id.
    /// </summary>
    Task<Result<long>> PostAsync(PostingRequest request, CancellationToken ct = default);

    /// <summary>Posts a mirror journal that cancels an earlier one, used when a document is cancelled.</summary>
    Task<Result<long>> ReverseAsync(long journalEntryId, string reason, CancellationToken ct = default);

    /// <summary>Resolves a slot to its account, or null when unmapped.</summary>
    Task<long?> ResolveAccountAsync(GlMappingSlot slot, CancellationToken ct = default);
}
