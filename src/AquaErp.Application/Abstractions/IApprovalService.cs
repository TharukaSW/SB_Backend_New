using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Application.Abstractions;

/// <summary>One step of a document approval chain as shown to the user.</summary>
public sealed record ApprovalStepDto(
    long Id,
    int SeqNo,
    long ApprovalLevelId,
    string ApprovalLevelName,
    ApprovalAction Action,
    long? ActionedByUserId,
    string? ActionedByName,
    DateTime? ActionedOn,
    string? Remarks,
    bool IsCurrent,
    bool CanCurrentUserAction);

/// <summary>Full approval state of one document.</summary>
public sealed record ApprovalStatusDto(
    TransactionTypeCode TransactionType,
    long DocumentId,
    string DocumentNo,
    bool IsFullyApproved,
    bool IsRejected,
    int? CurrentSeqNo,
    IReadOnlyList<ApprovalStepDto> Steps);

/// <summary>A document waiting on the signed in user, for the approvals inbox.</summary>
public sealed record PendingApprovalDto(
    TransactionTypeCode TransactionType,
    string TransactionName,
    long DocumentId,
    string DocumentNo,
    DateOnly DocumentDate,
    string PartyName,
    decimal Amount,
    int SeqNo,
    string ApprovalLevelName,
    DateTime SubmittedOn,
    string? SubmittedByName);

/// <summary>
/// Drives every document through its configured approval chain.
///
/// A transaction type may have any number of levels. Levels engage in sequence, and a level
/// whose minimum amount exceeds the document total is skipped, so a small purchase order can
/// clear on one signature while a large one collects several.
/// </summary>
public interface IApprovalService
{
    /// <summary>True when the transaction type has at least one active level that applies at this amount.</summary>
    Task<bool> RequiresApprovalAsync(TransactionTypeCode type, decimal amount, CancellationToken ct = default);

    /// <summary>Creates the pending steps for a document being submitted. Returns the number of steps raised.</summary>
    Task<Result<int>> InitiateAsync(
        TransactionTypeCode type, long documentId, string documentNo, decimal amount, CancellationToken ct = default);

    /// <summary>
    /// Records one approval by the current user. Returns true in the payload when this was the
    /// final outstanding step and the document may move to Approved.
    /// </summary>
    Task<Result<bool>> ApproveAsync(
        TransactionTypeCode type, long documentId, string? remarks, CancellationToken ct = default);

    /// <summary>Rejects the document at the current step. Remaining steps are abandoned.</summary>
    Task<Result> RejectAsync(
        TransactionTypeCode type, long documentId, string remarks, CancellationToken ct = default);

    Task<ApprovalStatusDto?> GetStatusAsync(
        TransactionTypeCode type, long documentId, CancellationToken ct = default);

    /// <summary>Everything currently sitting with the signed in user, across all transaction types.</summary>
    Task<IReadOnlyList<PendingApprovalDto>> GetPendingForCurrentUserAsync(CancellationToken ct = default);

    /// <summary>Discards the chain when a draft is cancelled before anyone acted on it.</summary>
    Task<Result> CancelAsync(TransactionTypeCode type, long documentId, CancellationToken ct = default);
}
