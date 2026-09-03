using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Masters;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Masters;

/// <summary>The simple masters this service can operate on, addressed by name from the route.</summary>
public enum LookupKind
{
    Unit,
    ItemCategory,
    Department,
    Designation,
    PaymentTerm,
    TaxCode,
    DamageReason,
    AdjustmentReason,
    ExpenseType,
    Bank
}

public interface ILookupService
{
    Task<PagedResult<LookupListDto>> GetPagedAsync(LookupKind kind, QueryParameters query, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> GetActiveAsync(LookupKind kind, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(LookupKind kind, SaveLookupRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(LookupKind kind, long id, SaveLookupRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(LookupKind kind, long id, CancellationToken ct = default);
    static bool TryParseKind(string name, out LookupKind kind)
        => Enum.TryParse(name, ignoreCase: true, out kind);
}

/// <summary>
/// One implementation for every code-and-name master.
///
/// Ten near-identical services were the alternative. They differ only in which extra column
/// they carry - a tax rate, a credit day count, a GL account - so those are projected into a
/// shared Value and RelatedId pair and the screens bind to one shape.
/// </summary>
public sealed class LookupService(IApplicationDbContext db, IActivityLogger activity) : ILookupService
{
    public Task<PagedResult<LookupListDto>> GetPagedAsync(
        LookupKind kind, QueryParameters query, CancellationToken ct = default)
        => kind switch
        {
            LookupKind.Unit => PageAsync(db.Units, query, ProjectUnit, ct),
            LookupKind.ItemCategory => PageAsync(db.ItemCategories, query, ProjectCategory, ct),
            LookupKind.Department => PageAsync(db.Departments, query, ProjectPlain<Department>(), ct),
            LookupKind.Designation => PageAsync(db.Designations, query, ProjectPlain<Designation>(), ct),
            LookupKind.PaymentTerm => PageAsync(db.PaymentTerms, query, ProjectPaymentTerm, ct),
            LookupKind.TaxCode => PageAsync(db.TaxCodes, query, ProjectTaxCode, ct),
            LookupKind.DamageReason => PageAsync(db.DamageReasons, query, ProjectPlain<DamageReason>(), ct),
            LookupKind.AdjustmentReason => PageAsync(db.AdjustmentReasons, query, ProjectPlain<AdjustmentReason>(), ct),
            LookupKind.ExpenseType => PageAsync(db.ExpenseTypes, query, ProjectExpenseType, ct),
            LookupKind.Bank => PageAsync(db.Banks, query, ProjectBank, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    public Task<IReadOnlyList<LookupDto>> GetActiveAsync(LookupKind kind, CancellationToken ct = default)
        => kind switch
        {
            LookupKind.Unit => OptionsAsync(db.Units, ct),
            LookupKind.ItemCategory => OptionsAsync(db.ItemCategories, ct),
            LookupKind.Department => OptionsAsync(db.Departments, ct),
            LookupKind.Designation => OptionsAsync(db.Designations, ct),
            LookupKind.PaymentTerm => OptionsAsync(db.PaymentTerms, ct),
            LookupKind.TaxCode => OptionsAsync(db.TaxCodes, ct),
            LookupKind.DamageReason => OptionsAsync(db.DamageReasons, ct),
            LookupKind.AdjustmentReason => OptionsAsync(db.AdjustmentReasons, ct),
            LookupKind.ExpenseType => OptionsAsync(db.ExpenseTypes, ct),
            LookupKind.Bank => OptionsAsync(db.Banks, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    /// <summary>
    /// Filters, counts and pages on the entity, then projects. Filtering after the projection is
    /// what EF cannot translate, so the order here matters.
    /// </summary>
    private static async Task<PagedResult<LookupListDto>> PageAsync<T>(
        IQueryable<T> source,
        QueryParameters query,
        Expression<Func<T, LookupListDto>> projection,
        CancellationToken ct) where T : class, ICodeNameEntity
    {
        source = source.AsNoTracking();

        if (query.IsActive is { } active) source = source.Where(x => x.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(x => x.Code.Contains(term) || x.Name.Contains(term));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(x => x.Code)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(projection)
            .ToListAsync(ct);

        return PagedResult<LookupListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    private static async Task<IReadOnlyList<LookupDto>> OptionsAsync<T>(
        IQueryable<T> source, CancellationToken ct) where T : class, ICodeNameEntity
        => await source
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new LookupDto(x.Id, x.Code, x.Name))
            .ToListAsync(ct);

    public async Task<Result<long>> CreateAsync(
        LookupKind kind, SaveLookupRequest request, CancellationToken ct = default)
    {
        var validation = ValidateBasics(request);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        if (await CodeExistsAsync(kind, request.Code, null, ct))
        {
            return Result<long>.Fail("DUPLICATE", $"Code {request.Code} is already in use.");
        }

        var id = await InsertAsync(kind, request, ct);
        await activity.LogAsync($"{kind.ToString().ToUpperInvariant()}_CREATED", kind.ToString(), id, request.Code, ct: ct);
        return Result<long>.Success(id);
    }

    public async Task<Result> UpdateAsync(
        LookupKind kind, long id, SaveLookupRequest request, CancellationToken ct = default)
    {
        var validation = ValidateBasics(request);
        if (validation.IsFailure) return validation;

        if (await CodeExistsAsync(kind, request.Code, id, ct))
        {
            return Result.Fail("DUPLICATE", $"Code {request.Code} is already in use.");
        }

        var updated = await ApplyUpdateAsync(kind, id, request, ct);
        if (!updated) return Result.Fail("NOT_FOUND", $"{kind} record not found.");

        await activity.LogAsync($"{kind.ToString().ToUpperInvariant()}_UPDATED", kind.ToString(), id, request.Code, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(LookupKind kind, long id, CancellationToken ct = default)
    {
        var inUse = await IsInUseAsync(kind, id, ct);
        if (inUse)
        {
            return Result.Fail("IN_USE",
                "This record is referenced elsewhere and cannot be deleted. Mark it inactive instead.");
        }

        var removed = await RemoveAsync(kind, id, ct);
        if (!removed) return Result.Fail("NOT_FOUND", $"{kind} record not found.");

        await activity.LogAsync($"{kind.ToString().ToUpperInvariant()}_DELETED", kind.ToString(), id, ct: ct);
        return Result.Success();
    }

    // Each master carries one extra column beyond code and name - a tax rate, a credit day
    // count, a GL account - so it is projected into the shared Value and RelatedId pair and
    // every screen binds to one shape.

    /// <summary>For masters whose only fields are code, name and active.</summary>
    private static Expression<Func<T, LookupListDto>> ProjectPlain<T>() where T : class, ICodeNameEntity
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, null, null, null);

    private static Expression<Func<Unit, LookupListDto>> ProjectUnit
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, x.DecimalPlaces, null, null);

    private static Expression<Func<ItemCategory, LookupListDto>> ProjectCategory
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, null, x.InventoryAccountId, null);

    private static Expression<Func<PaymentTerm, LookupListDto>> ProjectPaymentTerm
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, x.CreditDays, null, null);

    private static Expression<Func<TaxCode, LookupListDto>> ProjectTaxCode
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, x.Rate, null, null);

    private Expression<Func<ExpenseType, LookupListDto>> ProjectExpenseType
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, null, x.GlAccountId,
            db.ChartOfAccounts.Where(a => a.Id == x.GlAccountId)
                .Select(a => a.AccountCode + " " + a.AccountName).FirstOrDefault());

    private Expression<Func<Bank, LookupListDto>> ProjectBank
        => x => new LookupListDto(x.Id, x.Code, x.Name, x.IsActive, null, x.GlAccountId,
            db.ChartOfAccounts.Where(a => a.Id == x.GlAccountId)
                .Select(a => a.AccountCode + " " + a.AccountName).FirstOrDefault());

    private Task<bool> CodeExistsAsync(LookupKind kind, string code, long? excludeId, CancellationToken ct)
        => kind switch
        {
            LookupKind.Unit => db.Units.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.ItemCategory => db.ItemCategories.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.Department => db.Departments.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.Designation => db.Designations.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.PaymentTerm => db.PaymentTerms.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.TaxCode => db.TaxCodes.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.DamageReason => db.DamageReasons.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.AdjustmentReason => db.AdjustmentReasons.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.ExpenseType => db.ExpenseTypes.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            LookupKind.Bank => db.Banks.AnyAsync(x => x.Code == code && x.Id != excludeId, ct),
            _ => Task.FromResult(false)
        };

    private async Task<long> InsertAsync(LookupKind kind, SaveLookupRequest r, CancellationToken ct)
    {
        var code = r.Code.Trim();
        var name = r.Name.Trim();

        switch (kind)
        {
            case LookupKind.Unit:
                var unit = new Unit { Code = code, Name = name, IsActive = r.IsActive, DecimalPlaces = (int)(r.Value ?? 2) };
                db.Units.Add(unit); await db.SaveChangesAsync(ct); return unit.Id;

            case LookupKind.ItemCategory:
                var category = new ItemCategory { Code = code, Name = name, IsActive = r.IsActive, InventoryAccountId = r.RelatedId };
                db.ItemCategories.Add(category); await db.SaveChangesAsync(ct); return category.Id;

            case LookupKind.Department:
                var department = new Department { Code = code, Name = name, IsActive = r.IsActive };
                db.Departments.Add(department); await db.SaveChangesAsync(ct); return department.Id;

            case LookupKind.Designation:
                var designation = new Designation { Code = code, Name = name, IsActive = r.IsActive };
                db.Designations.Add(designation); await db.SaveChangesAsync(ct); return designation.Id;

            case LookupKind.PaymentTerm:
                var term = new PaymentTerm { Code = code, Name = name, IsActive = r.IsActive, CreditDays = (int)(r.Value ?? 0) };
                db.PaymentTerms.Add(term); await db.SaveChangesAsync(ct); return term.Id;

            case LookupKind.TaxCode:
                var tax = new TaxCode { Code = code, Name = name, IsActive = r.IsActive, Rate = r.Value ?? 0 };
                db.TaxCodes.Add(tax); await db.SaveChangesAsync(ct); return tax.Id;

            case LookupKind.DamageReason:
                var damage = new DamageReason { Code = code, Name = name, IsActive = r.IsActive };
                db.DamageReasons.Add(damage); await db.SaveChangesAsync(ct); return damage.Id;

            case LookupKind.AdjustmentReason:
                var adjustment = new AdjustmentReason { Code = code, Name = name, IsActive = r.IsActive };
                db.AdjustmentReasons.Add(adjustment); await db.SaveChangesAsync(ct); return adjustment.Id;

            case LookupKind.ExpenseType:
                var expense = new ExpenseType { Code = code, Name = name, IsActive = r.IsActive, GlAccountId = r.RelatedId };
                db.ExpenseTypes.Add(expense); await db.SaveChangesAsync(ct); return expense.Id;

            case LookupKind.Bank:
                var bank = new Bank { Code = code, Name = name, IsActive = r.IsActive, GlAccountId = r.RelatedId };
                db.Banks.Add(bank); await db.SaveChangesAsync(ct); return bank.Id;

            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private async Task<bool> ApplyUpdateAsync(LookupKind kind, long id, SaveLookupRequest r, CancellationToken ct)
    {
        var code = r.Code.Trim();
        var name = r.Name.Trim();

        switch (kind)
        {
            case LookupKind.Unit:
                var unit = await db.Units.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (unit is null) return false;
                unit.Code = code; unit.Name = name; unit.IsActive = r.IsActive;
                unit.DecimalPlaces = (int)(r.Value ?? unit.DecimalPlaces);
                break;

            case LookupKind.ItemCategory:
                var category = await db.ItemCategories.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (category is null) return false;
                category.Code = code; category.Name = name; category.IsActive = r.IsActive;
                category.InventoryAccountId = r.RelatedId;
                break;

            case LookupKind.Department:
                var department = await db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (department is null) return false;
                department.Code = code; department.Name = name; department.IsActive = r.IsActive;
                break;

            case LookupKind.Designation:
                var designation = await db.Designations.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (designation is null) return false;
                designation.Code = code; designation.Name = name; designation.IsActive = r.IsActive;
                break;

            case LookupKind.PaymentTerm:
                var term = await db.PaymentTerms.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (term is null) return false;
                term.Code = code; term.Name = name; term.IsActive = r.IsActive;
                term.CreditDays = (int)(r.Value ?? term.CreditDays);
                break;

            case LookupKind.TaxCode:
                var tax = await db.TaxCodes.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (tax is null) return false;
                tax.Code = code; tax.Name = name; tax.IsActive = r.IsActive;
                tax.Rate = r.Value ?? tax.Rate;
                break;

            case LookupKind.DamageReason:
                var damage = await db.DamageReasons.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (damage is null) return false;
                damage.Code = code; damage.Name = name; damage.IsActive = r.IsActive;
                break;

            case LookupKind.AdjustmentReason:
                var adjustment = await db.AdjustmentReasons.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (adjustment is null) return false;
                adjustment.Code = code; adjustment.Name = name; adjustment.IsActive = r.IsActive;
                break;

            case LookupKind.ExpenseType:
                var expense = await db.ExpenseTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (expense is null) return false;
                expense.Code = code; expense.Name = name; expense.IsActive = r.IsActive;
                expense.GlAccountId = r.RelatedId;
                break;

            case LookupKind.Bank:
                var bank = await db.Banks.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (bank is null) return false;
                bank.Code = code; bank.Name = name; bank.IsActive = r.IsActive;
                bank.GlAccountId = r.RelatedId;
                break;

            default:
                return false;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Blocks deletion of anything a transaction or another master still points at.</summary>
    private Task<bool> IsInUseAsync(LookupKind kind, long id, CancellationToken ct) => kind switch
    {
        LookupKind.Unit => db.Items.AnyAsync(x => x.UnitId == id, ct),
        LookupKind.ItemCategory => db.Items.AnyAsync(x => x.CategoryId == id, ct),
        LookupKind.Department => db.Employees.AnyAsync(x => x.DepartmentId == id, ct),
        LookupKind.Designation => db.Employees.AnyAsync(x => x.DesignationId == id, ct),
        LookupKind.PaymentTerm => db.Suppliers.AnyAsync(x => x.PaymentTermId == id, ct),
        LookupKind.TaxCode => db.Items.AnyAsync(x => x.TaxCodeId == id, ct),
        LookupKind.DamageReason => db.DamageNotes.AnyAsync(x => x.DamageReasonId == id, ct),
        LookupKind.AdjustmentReason => db.StockAdjustments.AnyAsync(x => x.AdjustmentReasonId == id, ct),
        LookupKind.ExpenseType => db.Expenses.AnyAsync(x => x.ExpenseTypeId == id, ct),
        LookupKind.Bank => db.Payments.AnyAsync(x => x.BankId == id, ct),
        _ => Task.FromResult(true)
    };

    private async Task<bool> RemoveAsync(LookupKind kind, long id, CancellationToken ct)
    {
        switch (kind)
        {
            case LookupKind.Unit:
                var unit = await db.Units.FindAsync([id], ct);
                if (unit is null) return false; db.Units.Remove(unit); break;

            case LookupKind.ItemCategory:
                var category = await db.ItemCategories.FindAsync([id], ct);
                if (category is null) return false; db.ItemCategories.Remove(category); break;

            case LookupKind.Department:
                var department = await db.Departments.FindAsync([id], ct);
                if (department is null) return false; db.Departments.Remove(department); break;

            case LookupKind.Designation:
                var designation = await db.Designations.FindAsync([id], ct);
                if (designation is null) return false; db.Designations.Remove(designation); break;

            case LookupKind.PaymentTerm:
                var term = await db.PaymentTerms.FindAsync([id], ct);
                if (term is null) return false; db.PaymentTerms.Remove(term); break;

            case LookupKind.TaxCode:
                var tax = await db.TaxCodes.FindAsync([id], ct);
                if (tax is null) return false; db.TaxCodes.Remove(tax); break;

            case LookupKind.DamageReason:
                var damage = await db.DamageReasons.FindAsync([id], ct);
                if (damage is null) return false; db.DamageReasons.Remove(damage); break;

            case LookupKind.AdjustmentReason:
                var adjustment = await db.AdjustmentReasons.FindAsync([id], ct);
                if (adjustment is null) return false; db.AdjustmentReasons.Remove(adjustment); break;

            case LookupKind.ExpenseType:
                var expense = await db.ExpenseTypes.FindAsync([id], ct);
                if (expense is null) return false; db.ExpenseTypes.Remove(expense); break;

            case LookupKind.Bank:
                var bank = await db.Banks.FindAsync([id], ct);
                if (bank is null) return false; db.Banks.Remove(bank); break;

            default:
                return false;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    private static Result ValidateBasics(SaveLookupRequest request)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Code)) errors.Add("A code is required.");
        if (string.IsNullOrWhiteSpace(request.Name)) errors.Add("A name is required.");
        if (request.Value is < 0) errors.Add("The value cannot be negative.");

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The record could not be saved.", errors);
    }
}
