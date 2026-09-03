using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using AquaErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Services;

/// <summary>
/// Walks documents through their configured approval chain.
///
/// Submitting a document snapshots the chain that applies at that amount into ApprovalLogs,
/// so a later change to the setup cannot alter a document already in flight. Steps are then
/// taken strictly in sequence, and only by a user who holds that level for that transaction
/// type. Administrators can act on any step, which keeps the plant running when an approver
/// is away.
/// </summary>
public sealed class ApprovalService(
    AquaErpDbContext db,
    ICurrentUser currentUser,
    IDateTimeProvider clock) : IApprovalService
{
    public async Task<bool> RequiresApprovalAsync(
        TransactionTypeCode type, decimal amount, CancellationToken ct = default)
        => await db.TransactionApprovalSetups
            .AnyAsync(s => s.TransactionType == type && s.IsActive && s.MinimumAmount <= amount, ct);

    public async Task<Result<int>> InitiateAsync(
        TransactionTypeCode type, long documentId, string documentNo, decimal amount, CancellationToken ct = default)
    {
        var existing = await db.ApprovalLogs
            .Where(l => l.TransactionType == type && l.DocumentId == documentId)
            .ToListAsync(ct);

        if (existing.Any(l => l.Action != ApprovalAction.Pending))
        {
            return Result<int>.Fail("ALREADY_IN_APPROVAL",
                "This document has already been through part of its approval chain.");
        }

        // Resubmitting a rejected or recalled document starts a fresh chain.
        if (existing.Count > 0) db.ApprovalLogs.RemoveRange(existing);

        var steps = await db.TransactionApprovalSetups
            .Where(s => s.TransactionType == type && s.IsActive && s.MinimumAmount <= amount)
            .OrderBy(s => s.SeqNo)
            .ToListAsync(ct);

        if (steps.Count == 0)
        {
            // No chain configured at this value, so the document is approved on submission.
            return Result<int>.Success(0);
        }

        foreach (var step in steps)
        {
            db.ApprovalLogs.Add(new ApprovalLog
            {
                TransactionType = type,
                DocumentId = documentId,
                DocumentNo = documentNo,
                ApprovalLevelId = step.ApprovalLevelId,
                SeqNo = step.SeqNo,
                Action = ApprovalAction.Pending,
                DocumentAmount = amount,
                CreatedOn = clock.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
        return Result<int>.Success(steps.Count);
    }

    public async Task<Result<bool>> ApproveAsync(
        TransactionTypeCode type, long documentId, string? remarks, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result<bool>.Fail("UNAUTHENTICATED", "You must be signed in to approve.");
        }

        var steps = await db.ApprovalLogs
            .Where(l => l.TransactionType == type && l.DocumentId == documentId)
            .OrderBy(l => l.SeqNo)
            .ToListAsync(ct);

        if (steps.Count == 0)
        {
            return Result<bool>.Fail("NO_APPROVAL_CHAIN", "This document has no approval steps raised against it.");
        }

        if (steps.Any(s => s.Action == ApprovalAction.Rejected))
        {
            return Result<bool>.Fail("ALREADY_REJECTED", "This document has been rejected and cannot be approved.");
        }

        var current = steps.FirstOrDefault(s => s.Action == ApprovalAction.Pending);
        if (current is null)
        {
            return Result<bool>.Fail("ALREADY_APPROVED", "Every approval step on this document is complete.");
        }

        if (!await CanUserActionAsync(userId, type, current.ApprovalLevelId, ct))
        {
            var levelName = await db.ApprovalLevels
                .Where(l => l.Id == current.ApprovalLevelId).Select(l => l.Name).FirstOrDefaultAsync(ct);
            return Result<bool>.Fail("NOT_AUTHORISED_FOR_LEVEL",
                $"You do not hold the {levelName} approval level for this transaction.");
        }

        current.Action = ApprovalAction.Approved;
        current.ActionedByUserId = userId;
        current.ActionedOn = clock.UtcNow;
        current.Remarks = remarks;

        await db.SaveChangesAsync(ct);

        var isFinal = steps.All(s => s.Action != ApprovalAction.Pending);
        return Result<bool>.Success(isFinal);
    }

    public async Task<Result> RejectAsync(
        TransactionTypeCode type, long documentId, string remarks, CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail("UNAUTHENTICATED", "You must be signed in to reject.");
        }

        if (string.IsNullOrWhiteSpace(remarks))
        {
            return Result.Fail("REMARKS_REQUIRED", "A reason is required when rejecting a document.");
        }

        var steps = await db.ApprovalLogs
            .Where(l => l.TransactionType == type && l.DocumentId == documentId)
            .OrderBy(l => l.SeqNo)
            .ToListAsync(ct);

        var current = steps.FirstOrDefault(s => s.Action == ApprovalAction.Pending);
        if (current is null)
        {
            return Result.Fail("NOTHING_PENDING", "There is no outstanding approval step on this document.");
        }

        if (!await CanUserActionAsync(userId, type, current.ApprovalLevelId, ct))
        {
            return Result.Fail("NOT_AUTHORISED_FOR_LEVEL",
                "You do not hold the approval level required to act on this document.");
        }

        current.Action = ApprovalAction.Rejected;
        current.ActionedByUserId = userId;
        current.ActionedOn = clock.UtcNow;
        current.Remarks = remarks;

        // Later steps never run once a document is rejected; mark them so the trail is explicit.
        foreach (var later in steps.Where(s => s.SeqNo > current.SeqNo && s.Action == ApprovalAction.Pending))
        {
            later.Action = ApprovalAction.Skipped;
            later.ActionedOn = clock.UtcNow;
            later.Remarks = "Skipped because an earlier level rejected the document.";
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<ApprovalStatusDto?> GetStatusAsync(
        TransactionTypeCode type, long documentId, CancellationToken ct = default)
    {
        var steps = await db.ApprovalLogs
            .AsNoTracking()
            .Where(l => l.TransactionType == type && l.DocumentId == documentId)
            .OrderBy(l => l.SeqNo)
            .Select(l => new
            {
                l.Id,
                l.SeqNo,
                l.ApprovalLevelId,
                LevelName = l.ApprovalLevel.Name,
                l.Action,
                l.ActionedByUserId,
                ActionedByName = l.ActionedByUser != null ? l.ActionedByUser.FullName : null,
                l.ActionedOn,
                l.Remarks,
                l.DocumentNo
            })
            .ToListAsync(ct);

        if (steps.Count == 0) return null;

        var currentSeq = steps.FirstOrDefault(s => s.Action == ApprovalAction.Pending)?.SeqNo;
        var userId = currentUser.UserId;

        var actionable = new List<ApprovalStepDto>(steps.Count);
        foreach (var step in steps)
        {
            var isCurrent = step.SeqNo == currentSeq;
            var canAction = isCurrent && userId is { } uid
                && await CanUserActionAsync(uid, type, step.ApprovalLevelId, ct);

            actionable.Add(new ApprovalStepDto(
                step.Id, step.SeqNo, step.ApprovalLevelId, step.LevelName, step.Action,
                step.ActionedByUserId, step.ActionedByName, step.ActionedOn, step.Remarks,
                isCurrent, canAction));
        }

        return new ApprovalStatusDto(
            type, documentId, steps[0].DocumentNo,
            IsFullyApproved: steps.All(s => s.Action == ApprovalAction.Approved),
            IsRejected: steps.Any(s => s.Action == ApprovalAction.Rejected),
            CurrentSeqNo: currentSeq,
            Steps: actionable);
    }

    public async Task<IReadOnlyList<PendingApprovalDto>> GetPendingForCurrentUserAsync(CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId) return [];

        // The levels this user may act on, or every level when they are an administrator.
        var levelsByType = currentUser.IsAdministrator
            ? null
            : await db.UserApprovalLevels
                .AsNoTracking()
                .Where(u => u.UserId == userId && u.IsActive)
                .Select(u => new { u.TransactionType, u.ApprovalLevelId })
                .ToListAsync(ct);

        if (levelsByType is { Count: 0 }) return [];

        var query = db.ApprovalLogs
            .AsNoTracking()
            .Where(l => l.Action == ApprovalAction.Pending);

        var candidates = await query
            .Select(l => new
            {
                l.TransactionType,
                l.DocumentId,
                l.DocumentNo,
                l.ApprovalLevelId,
                LevelName = l.ApprovalLevel.Name,
                l.SeqNo,
                l.DocumentAmount,
                l.CreatedOn
            })
            .ToListAsync(ct);

        var pending = new List<PendingApprovalDto>();

        foreach (var group in candidates.GroupBy(c => new { c.TransactionType, c.DocumentId }))
        {
            // Only the earliest outstanding step of a document is actionable.
            var step = group.OrderBy(g => g.SeqNo).First();

            var holdsLevel = levelsByType is null
                || levelsByType.Any(l => l.TransactionType == step.TransactionType
                                         && l.ApprovalLevelId == step.ApprovalLevelId);
            if (!holdsLevel) continue;

            pending.Add(new PendingApprovalDto(
                step.TransactionType,
                TransactionTypeNames.Describe(step.TransactionType),
                step.DocumentId,
                step.DocumentNo,
                DateOnly.FromDateTime(step.CreatedOn),
                PartyName: string.Empty,
                step.DocumentAmount,
                step.SeqNo,
                step.LevelName,
                step.CreatedOn,
                SubmittedByName: null));
        }

        return pending.OrderBy(p => p.SubmittedOn).ToList();
    }

    public async Task<Result> CancelAsync(TransactionTypeCode type, long documentId, CancellationToken ct = default)
    {
        var steps = await db.ApprovalLogs
            .Where(l => l.TransactionType == type && l.DocumentId == documentId)
            .ToListAsync(ct);

        if (steps.Count == 0) return Result.Success();

        db.ApprovalLogs.RemoveRange(steps);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Administrators may act on any level; everyone else must hold the exact level.</summary>
    private async Task<bool> CanUserActionAsync(
        long userId, TransactionTypeCode type, long approvalLevelId, CancellationToken ct)
    {
        if (currentUser.IsAdministrator) return true;

        return await db.UserApprovalLevels.AnyAsync(
            u => u.UserId == userId
                 && u.TransactionType == type
                 && u.ApprovalLevelId == approvalLevelId
                 && u.IsActive, ct);
    }
}

/// <summary>Human readable names for transaction types, used by the approvals inbox and setup screens.</summary>
public static class TransactionTypeNames
{
    public static string Describe(TransactionTypeCode type) => type switch
    {
        TransactionTypeCode.PurchaseOrder => "Purchase Order",
        TransactionTypeCode.DirectPurchaseOrder => "Direct Purchase Order",
        TransactionTypeCode.Grn => "Goods Received Note",
        TransactionTypeCode.DirectGrn => "Direct GRN",
        TransactionTypeCode.SupplierReturn => "Supplier Return",
        TransactionTypeCode.DamageNote => "Damage Note",
        TransactionTypeCode.StockAdjustment => "Stock Adjustment",
        TransactionTypeCode.SalesOrder => "Sales Order",
        TransactionTypeCode.Dispatch => "Dispatch",
        TransactionTypeCode.Production => "Production Order",
        TransactionTypeCode.SalesInvoice => "Sales Invoice",
        TransactionTypeCode.PurchaseInvoice => "Purchase Invoice",
        TransactionTypeCode.Receipt => "Receipt",
        TransactionTypeCode.PaymentVoucher => "Payment Voucher",
        TransactionTypeCode.Expense => "Expense",
        TransactionTypeCode.SalaryRun => "Salary Run",
        TransactionTypeCode.JournalVoucher => "Journal Voucher",
        _ => type.ToString()
    };
}
