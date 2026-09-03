using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Finance;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Finance;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Finance;

/// <summary>
/// Operating costs that never pass through inventory: electricity, fuel, repairs, rent.
///
/// The expense type carries its own GL account, so a voucher posts to the right line of the
/// profit and loss without any slot lookup. That also means adding a new kind of expense is a
/// master file entry rather than a code change.
/// </summary>
public sealed class ExpenseService(
    IApplicationDbContext db,
    IDocumentNumberService numbers,
    IApprovalService approvals,
    IGlPostingService gl,
    IActivityLogger activity,
    IDateTimeProvider clock,
    ICurrentUser currentUser) : IExpenseService
{
    private const TransactionTypeCode Type = TransactionTypeCode.Expense;

    public async Task<PagedResult<ExpenseListDto>> GetPagedAsync(
        ExpenseQuery query, CancellationToken ct = default)
    {
        var source = db.Expenses.AsNoTracking();

        if (query.ExpenseTypeId is { } typeId) source = source.Where(e => e.ExpenseTypeId == typeId);
        if (query.Method is { } method) source = source.Where(e => (int)e.Method == method);
        if (query.Status is { } status) source = source.Where(e => (int)e.Status == status);
        if (query.FromDate is { } from) source = source.Where(e => e.ExpenseDate >= from);
        if (query.ToDate is { } to) source = source.Where(e => e.ExpenseDate <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(e =>
                e.ExpenseNo.Contains(term) ||
                (e.PaidTo != null && e.PaidTo.Contains(term)) ||
                (e.BillNo != null && e.BillNo.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(e => new ExpenseListDto(
                e.Id, e.ExpenseNo, e.ExpenseDate, e.ExpenseTypeId, e.ExpenseType.Name,
                e.PaidTo, e.NetTotal, (int)e.Method, e.Method.ToString(),
                (int)e.Status, e.Status.ToString(), e.IsPosted))
            .ToListAsync(ct);

        return PagedResult<ExpenseListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<ExpenseDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var expense = await db.Expenses
            .AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new
            {
                e.Id, e.ExpenseNo, e.ExpenseDate, e.ExpenseTypeId,
                ExpenseTypeName = e.ExpenseType.Name,
                e.PaidTo, e.Amount, e.TaxAmount, e.NetTotal,
                e.Method, e.BankId, BankName = e.Bank != null ? e.Bank.Name : null,
                e.ReferenceNo, e.BillNo, e.Remarks,
                e.Status, e.IsPosted, e.JournalEntryId
            })
            .FirstOrDefaultAsync(ct);

        if (expense is null) return null;

        var approval = await approvals.GetStatusAsync(Type, id, ct);

        return new ExpenseDetailDto(
            expense.Id, expense.ExpenseNo, expense.ExpenseDate, expense.ExpenseTypeId,
            expense.ExpenseTypeName, expense.PaidTo, expense.Amount, expense.TaxAmount, expense.NetTotal,
            (int)expense.Method, expense.Method.ToString(), expense.BankId, expense.BankName,
            expense.ReferenceNo, expense.BillNo, expense.Remarks,
            (int)expense.Status, expense.Status.ToString(), expense.IsPosted, expense.JournalEntryId,
            approval);
    }

    public async Task<Result<long>> CreateAsync(SaveExpenseRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        var expense = new Expense
        {
            ExpenseNo = await numbers.NextAsync(Type, request.ExpenseDate, ct),
            ExpenseDate = request.ExpenseDate,
            ExpenseTypeId = request.ExpenseTypeId,
            PaidTo = request.PaidTo,
            Amount = request.Amount,
            TaxAmount = request.TaxAmount,
            NetTotal = Round(request.Amount + request.TaxAmount),
            Method = (PaymentMethod)request.Method,
            BankId = request.BankId,
            ReferenceNo = request.ReferenceNo,
            BillNo = request.BillNo,
            Remarks = request.Remarks,
            Status = DocumentStatus.Draft
        };

        db.Expenses.Add(expense);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("EXPENSE_CREATED", nameof(Expense), expense.Id, expense.ExpenseNo, ct: ct);
        return Result<long>.Success(expense.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveExpenseRequest request, CancellationToken ct = default)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Result.Fail("NOT_FOUND", "Expense not found.");

        if (expense.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"An expense can only be edited while it is Draft or Rejected. This one is {expense.Status}.");
        }

        var validation = await ValidateAsync(request, ct);
        if (validation.IsFailure) return validation;

        expense.ExpenseDate = request.ExpenseDate;
        expense.ExpenseTypeId = request.ExpenseTypeId;
        expense.PaidTo = request.PaidTo;
        expense.Amount = request.Amount;
        expense.TaxAmount = request.TaxAmount;
        expense.NetTotal = Round(request.Amount + request.TaxAmount);
        expense.Method = (PaymentMethod)request.Method;
        expense.BankId = request.BankId;
        expense.ReferenceNo = request.ReferenceNo;
        expense.BillNo = request.BillNo;
        expense.Remarks = request.Remarks;
        expense.Status = DocumentStatus.Draft;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("EXPENSE_UPDATED", nameof(Expense), expense.Id, expense.ExpenseNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Result.Fail("NOT_FOUND", "Expense not found.");

        if (expense.Status != DocumentStatus.Draft || expense.IsPosted)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an unposted draft expense can be deleted.");
        }

        db.Expenses.Remove(expense);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("EXPENSE_DELETED", nameof(Expense), id, expense.ExpenseNo, ct: ct);
        return Result.Success();
    }

    public async Task<Result> SubmitAsync(long id, CancellationToken ct = default)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Result.Fail("NOT_FOUND", "Expense not found.");

        if (expense.Status is not (DocumentStatus.Draft or DocumentStatus.Rejected))
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only a draft or rejected expense can be submitted. This one is {expense.Status}.");
        }

        var initiated = await approvals.InitiateAsync(Type, expense.Id, expense.ExpenseNo, expense.NetTotal, ct);
        if (initiated.IsFailure) return Result.Fail(initiated.ErrorCode!, initiated.ErrorMessage!);

        expense.SubmittedOn = clock.UtcNow;
        expense.SubmittedBy = currentUser.UserId;

        if (initiated.Value > 0)
        {
            expense.Status = DocumentStatus.PendingApproval;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        return await PostAsync(expense, ct);
    }

    public async Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Result.Fail("NOT_FOUND", "Expense not found.");

        if (expense.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE",
                $"Only an expense awaiting approval can be approved. This one is {expense.Status}.");
        }

        var result = await approvals.ApproveAsync(Type, expense.Id, remarks, ct);
        if (result.IsFailure) return Result.Fail(result.ErrorCode!, result.ErrorMessage!);

        if (!result.Value) return Result.Success();

        return await PostAsync(expense, ct);
    }

    public async Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Result.Fail("NOT_FOUND", "Expense not found.");

        if (expense.Status != DocumentStatus.PendingApproval)
        {
            return Result.Fail("INVALID_DOCUMENT_STATE", "Only an expense awaiting approval can be rejected.");
        }

        var result = await approvals.RejectAsync(Type, expense.Id, remarks, ct);
        if (result.IsFailure) return result;

        expense.Status = DocumentStatus.Rejected;
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("EXPENSE_REJECTED", nameof(Expense), expense.Id, expense.ExpenseNo, remarks, ct);
        return Result.Success();
    }

    private async Task<Result> PostAsync(Expense expense, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);

        // The expense type's own account takes priority; the general slot is only a fallback
        // for a type that has not been mapped yet.
        var expenseAccountId = await db.ExpenseTypes
            .Where(t => t.Id == expense.ExpenseTypeId)
            .Select(t => t.GlAccountId)
            .FirstOrDefaultAsync(ct);

        var settlementSlot = expense.Method == PaymentMethod.Cash
            ? GlMappingSlot.Cash
            : GlMappingSlot.Bank;

        var lines = new List<PostingLine>
        {
            new(GlMappingSlot.GeneralExpense, expense.Amount, 0,
                $"Expense {expense.ExpenseNo}", ExplicitAccountId: expenseAccountId),
            new(settlementSlot, 0, expense.NetTotal, $"Expense {expense.ExpenseNo}")
        };

        if (expense.TaxAmount != 0)
        {
            lines.Add(new PostingLine(GlMappingSlot.InputTax, expense.TaxAmount, 0,
                $"Input tax on {expense.ExpenseNo}"));
        }

        var glResult = await gl.PostAsync(new PostingRequest(
            Type, expense.Id, expense.ExpenseNo, expense.ExpenseDate,
            $"{expense.PaidTo ?? "Expense"} on {expense.ExpenseNo}", lines), ct);

        if (glResult.IsFailure)
        {
            await transaction.RollbackAsync(ct);
            return Result.Fail(glResult.ErrorCode!, glResult.ErrorMessage!, glResult.Details);
        }

        expense.Status = DocumentStatus.Completed;
        expense.ApprovedOn = clock.UtcNow;
        expense.ApprovedBy = currentUser.UserId;
        expense.IsPosted = true;
        expense.PostedOn = clock.UtcNow;
        expense.JournalEntryId = glResult.Value == 0 ? null : glResult.Value;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("EXPENSE_POSTED", nameof(Expense), expense.Id, expense.ExpenseNo,
            $"{expense.NetTotal:N2} to {expense.PaidTo}", ct);

        return Result.Success();
    }

    private async Task<Result> ValidateAsync(SaveExpenseRequest request, CancellationToken ct)
    {
        var errors = new List<string>();

        if (request.Amount <= 0) errors.Add("The expense amount must be above zero.");
        if (request.TaxAmount < 0) errors.Add("The tax amount cannot be negative.");
        if (!Enum.IsDefined((PaymentMethod)request.Method)) errors.Add("The payment method is not recognised.");

        if (request.ExpenseDate > clock.Today)
            errors.Add("An expense cannot be dated in the future.");

        if (!await db.ExpenseTypes.AnyAsync(t => t.Id == request.ExpenseTypeId && t.IsActive, ct))
            errors.Add("The selected expense type does not exist or is inactive.");

        // A non-cash payment needs to say which bank it left, or the ledger cannot settle it.
        if ((PaymentMethod)request.Method is not PaymentMethod.Cash && request.BankId is null)
        {
            errors.Add("Select the bank account this expense was paid from.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The expense could not be saved.", errors);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
