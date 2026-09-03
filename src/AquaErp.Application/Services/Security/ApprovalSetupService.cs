using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Security;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Security;

public interface IApprovalSetupService
{
    Task<IReadOnlyList<ApprovalLevelDto>> GetLevelsAsync(CancellationToken ct = default);
    Task<Result<long>> CreateLevelAsync(SaveApprovalLevelRequest request, CancellationToken ct = default);
    Task<Result> UpdateLevelAsync(long id, SaveApprovalLevelRequest request, CancellationToken ct = default);
    Task<Result> DeleteLevelAsync(long id, CancellationToken ct = default);

    Task<IReadOnlyList<TransactionTypeDto>> GetTransactionTypesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TransactionApprovalDto>> GetAllChainsAsync(CancellationToken ct = default);
    Task<TransactionApprovalDto?> GetChainAsync(int transactionType, CancellationToken ct = default);
    Task<Result> SaveChainAsync(SaveTransactionApprovalRequest request, CancellationToken ct = default);
}

/// <summary>
/// Configures how many signatures each kind of document needs and who may give them.
///
/// A transaction type may have any number of levels. They run in sequence, and a level with a
/// minimum amount only engages for documents at or above it, so a small purchase order can
/// clear on one signature while a large one collects three. This is the screen behind the
/// requirement to attach several access levels to one transaction.
/// </summary>
public sealed class ApprovalSetupService(
    IApplicationDbContext db,
    IActivityLogger activity) : IApprovalSetupService
{
    /// <summary>Documents that can be routed for approval. Journals and invoices post directly.</summary>
    private static readonly TransactionTypeCode[] ApprovableTypes =
    [
        TransactionTypeCode.PurchaseOrder,
        TransactionTypeCode.DirectPurchaseOrder,
        TransactionTypeCode.Grn,
        TransactionTypeCode.DirectGrn,
        TransactionTypeCode.SupplierReturn,
        TransactionTypeCode.DamageNote,
        TransactionTypeCode.StockAdjustment,
        TransactionTypeCode.SalesOrder,
        TransactionTypeCode.Dispatch,
        TransactionTypeCode.Production,
        TransactionTypeCode.Expense,
        TransactionTypeCode.PaymentVoucher,
        TransactionTypeCode.SalaryRun
    ];

    public async Task<IReadOnlyList<ApprovalLevelDto>> GetLevelsAsync(CancellationToken ct = default)
        => await db.ApprovalLevels
            .AsNoTracking()
            .OrderBy(l => l.Code)
            .Select(l => new ApprovalLevelDto(l.Id, l.Code, l.Name, l.Description, l.IsActive))
            .ToListAsync(ct);

    public async Task<Result<long>> CreateLevelAsync(
        SaveApprovalLevelRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateLevelAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var level = new ApprovalLevel
        {
            Code = request.Code.Trim(),
            Name = request.Name.Trim(),
            Description = request.Description,
            IsActive = request.IsActive
        };

        db.ApprovalLevels.Add(level);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("APPROVAL_LEVEL_CREATED", nameof(ApprovalLevel), level.Id, level.Code, ct: ct);
        return Result<long>.Success(level.Id);
    }

    public async Task<Result> UpdateLevelAsync(
        long id, SaveApprovalLevelRequest request, CancellationToken ct = default)
    {
        var level = await db.ApprovalLevels.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (level is null) return Result.Fail("NOT_FOUND", "Approval level not found.");

        var validation = await ValidateLevelAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        level.Code = request.Code.Trim();
        level.Name = request.Name.Trim();
        level.Description = request.Description;
        level.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("APPROVAL_LEVEL_UPDATED", nameof(ApprovalLevel), level.Id, level.Code, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteLevelAsync(long id, CancellationToken ct = default)
    {
        var level = await db.ApprovalLevels.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (level is null) return Result.Fail("NOT_FOUND", "Approval level not found.");

        if (await db.TransactionApprovalSetups.AnyAsync(s => s.ApprovalLevelId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This level is part of a transaction approval chain. Remove it from the chain first.");
        }

        // Historic approvals reference the level and must stay readable.
        if (await db.ApprovalLogs.AnyAsync(l => l.ApprovalLevelId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This level appears on past approvals. Mark it inactive instead of deleting it.");
        }

        db.ApprovalLevels.Remove(level);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("APPROVAL_LEVEL_DELETED", nameof(ApprovalLevel), id, level.Code, ct: ct);
        return Result.Success();
    }

    public Task<IReadOnlyList<TransactionTypeDto>> GetTransactionTypesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<TransactionTypeDto>>(
            Enum.GetValues<TransactionTypeCode>()
                .Select(t => new TransactionTypeDto(
                    (int)t, t.ToString(), Describe(t), ApprovableTypes.Contains(t)))
                .ToList());

    public async Task<IReadOnlyList<TransactionApprovalDto>> GetAllChainsAsync(CancellationToken ct = default)
    {
        var setups = await db.TransactionApprovalSetups
            .AsNoTracking()
            .OrderBy(s => s.TransactionType).ThenBy(s => s.SeqNo)
            .Select(s => new
            {
                s.TransactionType, s.Id, s.ApprovalLevelId,
                LevelName = s.ApprovalLevel.Name,
                s.SeqNo, s.IsMandatory, s.MinimumAmount, s.IsActive
            })
            .ToListAsync(ct);

        // Every approvable type is returned, whether or not it has a chain, so the screen shows
        // the full list and an empty chain reads as "no approval required".
        return ApprovableTypes
            .Select(type => new TransactionApprovalDto(
                (int)type, Describe(type),
                setups.Where(s => s.TransactionType == type)
                    .Select(s => new TransactionApprovalStepDto(
                        s.Id, s.ApprovalLevelId, s.LevelName, s.SeqNo,
                        s.IsMandatory, s.MinimumAmount, s.IsActive))
                    .ToList()))
            .ToList();
    }

    public async Task<TransactionApprovalDto?> GetChainAsync(int transactionType, CancellationToken ct = default)
    {
        if (!Enum.IsDefined((TransactionTypeCode)transactionType)) return null;

        var type = (TransactionTypeCode)transactionType;

        var steps = await db.TransactionApprovalSetups
            .AsNoTracking()
            .Where(s => s.TransactionType == type)
            .OrderBy(s => s.SeqNo)
            .Select(s => new TransactionApprovalStepDto(
                s.Id, s.ApprovalLevelId, s.ApprovalLevel.Name, s.SeqNo,
                s.IsMandatory, s.MinimumAmount, s.IsActive))
            .ToListAsync(ct);

        return new TransactionApprovalDto((int)type, Describe(type), steps);
    }

    /// <summary>
    /// Replaces the whole chain for one transaction type. Sending an empty list means the
    /// document type needs no approval and will post on submission.
    /// </summary>
    public async Task<Result> SaveChainAsync(
        SaveTransactionApprovalRequest request, CancellationToken ct = default)
    {
        if (!Enum.IsDefined((TransactionTypeCode)request.TransactionType))
        {
            return Result.Fail("INVALID_TRANSACTION_TYPE", "The transaction type is not recognised.");
        }

        var type = (TransactionTypeCode)request.TransactionType;

        if (!ApprovableTypes.Contains(type))
        {
            return Result.Fail("NOT_APPROVABLE", $"{Describe(type)} does not support an approval chain.");
        }

        var validation = await ValidateChainAsync(request, ct);
        if (validation.IsFailure) return validation;

        // Documents already in flight keep the chain snapshotted into their approval log, so
        // changing the setup here does not disturb them.
        var existing = await db.TransactionApprovalSetups
            .Where(s => s.TransactionType == type)
            .ToListAsync(ct);

        db.TransactionApprovalSetups.RemoveRange(existing);

        foreach (var step in request.Steps)
        {
            db.TransactionApprovalSetups.Add(new TransactionApprovalSetup
            {
                TransactionType = type,
                ApprovalLevelId = step.ApprovalLevelId,
                SeqNo = step.SeqNo,
                IsMandatory = step.IsMandatory,
                MinimumAmount = step.MinimumAmount,
                IsActive = step.IsActive
            });
        }

        await db.SaveChangesAsync(ct);

        await activity.LogAsync("APPROVAL_CHAIN_SAVED", nameof(TransactionApprovalSetup), null,
            Describe(type), $"{request.Steps.Count} levels configured", ct);

        return Result.Success();
    }

    private async Task<Result> ValidateChainAsync(
        SaveTransactionApprovalRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        var levelIds = request.Steps.Select(s => s.ApprovalLevelId).ToList();

        if (levelIds.Count != levelIds.Distinct().Count())
        {
            errors.Add("The same approval level appears more than once in the chain.");
        }

        var sequences = request.Steps.Select(s => s.SeqNo).ToList();
        if (sequences.Count != sequences.Distinct().Count())
        {
            errors.Add("Two levels have been given the same sequence number.");
        }

        if (sequences.Any(s => s < 1))
        {
            errors.Add("Sequence numbers start at 1.");
        }

        if (request.Steps.Any(s => s.MinimumAmount < 0))
        {
            errors.Add("A minimum amount cannot be negative.");
        }

        var valid = await db.ApprovalLevels
            .Where(l => levelIds.Contains(l.Id) && l.IsActive)
            .Select(l => l.Id).ToListAsync(ct);

        foreach (var missing in levelIds.Except(valid))
        {
            errors.Add($"Approval level {missing} does not exist or is inactive.");
        }

        // A later level with a lower threshold can never engage on its own, which is almost
        // always a mistake rather than an intention.
        var ordered = request.Steps.OrderBy(s => s.SeqNo).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].MinimumAmount < ordered[i - 1].MinimumAmount)
            {
                errors.Add(
                    $"Level at sequence {ordered[i].SeqNo} has a lower minimum amount than the level before it.");
            }
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The approval chain could not be saved.", errors);
    }

    private async Task<Result> ValidateLevelAsync(
        SaveApprovalLevelRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Code)) errors.Add("A code is required.");
        if (string.IsNullOrWhiteSpace(request.Name)) errors.Add("A name is required.");

        if (await db.ApprovalLevels.AnyAsync(l => l.Code == request.Code && l.Id != existingId, ct))
        {
            errors.Add($"Code {request.Code} is already in use.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The approval level could not be saved.", errors);
    }

    private static string Describe(TransactionTypeCode type) => type switch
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
