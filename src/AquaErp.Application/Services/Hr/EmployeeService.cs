using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Hr;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Hr;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Hr;

public interface IEmployeeService
{
    Task<PagedResult<EmployeeListDto>> GetPagedAsync(EmployeeQuery query, CancellationToken ct = default);
    Task<EmployeeDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveEmployeeRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveEmployeeRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default);
    Task<string> NextCodeAsync(CancellationToken ct = default);
}

public interface ISalaryComponentService
{
    Task<IReadOnlyList<SalaryComponentDto>> GetAllAsync(bool activeOnly, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveSalaryComponentRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveSalaryComponentRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
}

public interface IHolidayService
{
    Task<IReadOnlyList<HolidayDto>> GetAsync(int year, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveHolidayRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveHolidayRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
}

/// <summary>
/// The staff master. Kept apart from the login so a worker who never signs in still has a
/// record, and so someone keeps their attendance and payroll history if their login changes.
/// </summary>
public sealed class EmployeeService(IApplicationDbContext db, IActivityLogger activity) : IEmployeeService
{
    public async Task<PagedResult<EmployeeListDto>> GetPagedAsync(
        EmployeeQuery query, CancellationToken ct = default)
    {
        var source = db.Employees.AsNoTracking();

        if (query.DepartmentId is { } departmentId) source = source.Where(e => e.DepartmentId == departmentId);
        if (query.DesignationId is { } designationId) source = source.Where(e => e.DesignationId == designationId);
        if (query.SalaryType is { } salaryType) source = source.Where(e => (int)e.SalaryType == salaryType);
        if (query.IsActive is { } active) source = source.Where(e => e.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(e =>
                e.EmployeeCode.Contains(term) ||
                e.FullName.Contains(term) ||
                (e.Nic != null && e.Nic.Contains(term)) ||
                (e.Phone != null && e.Phone.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(e => e.EmployeeCode)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(e => new EmployeeListDto(
                e.Id, e.EmployeeCode, e.FullName, e.Nic, e.Phone,
                e.Department != null ? e.Department.Name : null,
                e.Designation != null ? e.Designation.Name : null,
                e.JoinedDate, (int)e.SalaryType, e.SalaryType.ToString(),
                e.BasicSalary, e.IsActive))
            .ToListAsync(ct);

        return PagedResult<EmployeeListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<EmployeeDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Employees
            .AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new EmployeeDetailDto(
                e.Id, e.EmployeeCode, e.FullName, e.Nic, e.Address, e.Phone, e.Email,
                e.DateOfBirth, e.JoinedDate, e.ResignedDate,
                e.DepartmentId, e.Department != null ? e.Department.Name : null,
                e.DesignationId, e.Designation != null ? e.Designation.Name : null,
                (int)e.SalaryType, e.BasicSalary, e.DailyRate, e.HourlyRate, e.OvertimeRate,
                e.IsEpfEligible, e.IsEtfEligible, e.EpfNo,
                e.BankName, e.BankBranch, e.BankAccountNo, e.IsActive,
                e.SalaryComponents.Select(c => new EmployeeComponentDto(
                    c.Id, c.SalaryComponentId, c.SalaryComponent.Code, c.SalaryComponent.Name,
                    (int)c.SalaryComponent.ComponentType, c.SalaryComponent.ComponentType.ToString(),
                    c.Value, c.SalaryComponent.IsEpfLiable, c.IsActive)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(SaveEmployeeRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var employee = new Employee();
        Apply(employee, request);
        ApplyComponents(employee, request.SalaryComponents);

        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("EMPLOYEE_CREATED", nameof(Employee), employee.Id, employee.EmployeeCode, ct: ct);
        return Result<long>.Success(employee.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveEmployeeRequest request, CancellationToken ct = default)
    {
        var employee = await db.Employees
            .Include(e => e.SalaryComponents)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (employee is null) return Result.Fail("NOT_FOUND", "Employee not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        Apply(employee, request);

        db.EmployeeSalaryComponents.RemoveRange(employee.SalaryComponents);
        employee.SalaryComponents.Clear();
        ApplyComponents(employee, request.SalaryComponents);

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("EMPLOYEE_UPDATED", nameof(Employee), employee.Id, employee.EmployeeCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null) return Result.Fail("NOT_FOUND", "Employee not found.");

        if (await db.AttendanceDaily.AnyAsync(a => a.EmployeeId == id, ct)
            || await db.SalaryRecords.AnyAsync(r => r.EmployeeId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This employee has attendance or salary history and cannot be deleted. Mark them inactive instead.");
        }

        if (await db.Users.AnyAsync(u => u.EmployeeId == id, ct))
        {
            return Result.Fail("IN_USE",
                "A user account is linked to this employee. Unlink it before deleting.");
        }

        db.Employees.Remove(employee);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("EMPLOYEE_DELETED", nameof(Employee), employee.Id, employee.EmployeeCode, ct: ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default)
    {
        var source = db.Employees.AsNoTracking().Where(e => e.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            source = source.Where(e => e.EmployeeCode.Contains(term) || e.FullName.Contains(term));
        }

        return await source
            .OrderBy(e => e.FullName).Take(50)
            .Select(e => new LookupDto(e.Id, e.EmployeeCode, e.FullName))
            .ToListAsync(ct);
    }

    public async Task<string> NextCodeAsync(CancellationToken ct = default)
    {
        var codes = await db.Employees
            .IgnoreQueryFilters()
            .Where(e => e.EmployeeCode.StartsWith("EMP"))
            .Select(e => e.EmployeeCode)
            .ToListAsync(ct);

        var highest = codes
            .Select(code => int.TryParse(code[3..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"EMP{(highest + 1).ToString().PadLeft(4, '0')}";
    }

    private async Task<Result> ValidateAsync(SaveEmployeeRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.EmployeeCode)) errors.Add("An employee code is required.");
        if (string.IsNullOrWhiteSpace(request.FullName)) errors.Add("A full name is required.");

        if (!Enum.IsDefined((SalaryType)request.SalaryType)) errors.Add("The salary type is not recognised.");

        if (request.BasicSalary < 0) errors.Add("The basic salary cannot be negative.");
        if (request.DailyRate < 0) errors.Add("The daily rate cannot be negative.");
        if (request.HourlyRate < 0) errors.Add("The hourly rate cannot be negative.");
        if (request.OvertimeRate < 0) errors.Add("The overtime rate cannot be negative.");

        // Whichever rate the salary type depends on has to be set, or the payslip comes out zero.
        switch ((SalaryType)request.SalaryType)
        {
            case SalaryType.Monthly when request.BasicSalary <= 0:
                errors.Add("A monthly paid employee needs a basic salary above zero.");
                break;
            case SalaryType.Daily when request.DailyRate <= 0:
                errors.Add("A daily paid employee needs a daily rate above zero.");
                break;
            case SalaryType.Hourly when request.HourlyRate <= 0:
                errors.Add("An hourly paid employee needs an hourly rate above zero.");
                break;
        }

        if (request.ResignedDate is { } resigned && resigned < request.JoinedDate)
        {
            errors.Add("The resignation date cannot be before the joining date.");
        }

        if (await db.Employees.IgnoreQueryFilters()
                .AnyAsync(e => e.EmployeeCode == request.EmployeeCode && e.Id != existingId && !e.IsDeleted, ct))
        {
            errors.Add($"Employee code {request.EmployeeCode} is already in use.");
        }

        if (!string.IsNullOrWhiteSpace(request.Nic)
            && await db.Employees.IgnoreQueryFilters()
                .AnyAsync(e => e.Nic == request.Nic && e.Id != existingId && !e.IsDeleted, ct))
        {
            errors.Add($"NIC {request.Nic} is already registered against another employee.");
        }

        var componentIds = request.SalaryComponents.Select(c => c.SalaryComponentId).ToList();
        if (componentIds.Count != componentIds.Distinct().Count())
        {
            errors.Add("The same salary component has been added more than once.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The employee could not be saved.", errors);
    }

    private static void Apply(Employee employee, SaveEmployeeRequest request)
    {
        employee.EmployeeCode = request.EmployeeCode.Trim();
        employee.FullName = request.FullName.Trim();
        employee.Nic = string.IsNullOrWhiteSpace(request.Nic) ? null : request.Nic.Trim();
        employee.Address = request.Address;
        employee.Phone = request.Phone;
        employee.Email = request.Email;
        employee.DateOfBirth = request.DateOfBirth;
        employee.JoinedDate = request.JoinedDate;
        employee.ResignedDate = request.ResignedDate;
        employee.DepartmentId = request.DepartmentId;
        employee.DesignationId = request.DesignationId;
        employee.SalaryType = (SalaryType)request.SalaryType;
        employee.BasicSalary = request.BasicSalary;
        employee.DailyRate = request.DailyRate;
        employee.HourlyRate = request.HourlyRate;
        employee.OvertimeRate = request.OvertimeRate;
        employee.IsEpfEligible = request.IsEpfEligible;
        employee.IsEtfEligible = request.IsEtfEligible;
        employee.EpfNo = request.EpfNo;
        employee.BankName = request.BankName;
        employee.BankBranch = request.BankBranch;
        employee.BankAccountNo = request.BankAccountNo;
        employee.IsActive = request.IsActive;
    }

    private static void ApplyComponents(Employee employee, IReadOnlyList<SaveEmployeeComponentRequest> components)
    {
        foreach (var component in components)
        {
            employee.SalaryComponents.Add(new EmployeeSalaryComponent
            {
                SalaryComponentId = component.SalaryComponentId,
                Value = component.Value,
                IsActive = component.IsActive
            });
        }
    }
}

public sealed class SalaryComponentService(IApplicationDbContext db, IActivityLogger activity) : ISalaryComponentService
{
    public async Task<IReadOnlyList<SalaryComponentDto>> GetAllAsync(bool activeOnly, CancellationToken ct = default)
    {
        var source = db.SalaryComponents.AsNoTracking();
        if (activeOnly) source = source.Where(c => c.IsActive);

        return await source
            .OrderBy(c => c.ComponentType).ThenBy(c => c.Name)
            .Select(c => new SalaryComponentDto(
                c.Id, c.Code, c.Name,
                (int)c.ComponentType, c.ComponentType.ToString(),
                (int)c.CalculationType, c.CalculationType.ToString(),
                c.DefaultValue, c.IsEpfLiable, c.AffectsGross, c.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Result<long>> CreateAsync(SaveSalaryComponentRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var component = new SalaryComponent();
        Apply(component, request);

        db.SalaryComponents.Add(component);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SALARY_COMPONENT_CREATED", nameof(SalaryComponent), component.Id, component.Code, ct: ct);
        return Result<long>.Success(component.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveSalaryComponentRequest request, CancellationToken ct = default)
    {
        var component = await db.SalaryComponents.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (component is null) return Result.Fail("NOT_FOUND", "Salary component not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        Apply(component, request);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SALARY_COMPONENT_UPDATED", nameof(SalaryComponent), component.Id, component.Code, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var component = await db.SalaryComponents.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (component is null) return Result.Fail("NOT_FOUND", "Salary component not found.");

        if (await db.EmployeeSalaryComponents.AnyAsync(c => c.SalaryComponentId == id, ct)
            || await db.SalaryRecordComponents.AnyAsync(c => c.SalaryComponentId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This component is assigned to staff or appears on past payslips. Mark it inactive instead.");
        }

        db.SalaryComponents.Remove(component);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SALARY_COMPONENT_DELETED", nameof(SalaryComponent), id, component.Code, ct: ct);
        return Result.Success();
    }

    private async Task<Result> ValidateAsync(
        SaveSalaryComponentRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Code)) errors.Add("A code is required.");
        if (string.IsNullOrWhiteSpace(request.Name)) errors.Add("A name is required.");
        if (request.DefaultValue < 0) errors.Add("The default value cannot be negative.");

        if (!Enum.IsDefined((SalaryComponentType)request.ComponentType))
            errors.Add("The component type is not recognised.");
        if (!Enum.IsDefined((SalaryCalculationType)request.CalculationType))
            errors.Add("The calculation type is not recognised.");

        // A percentage over one hundred is almost always a typo for an amount.
        if (request.CalculationType != (int)SalaryCalculationType.FixedAmount && request.DefaultValue > 100)
            errors.Add("A percentage based component cannot exceed 100.");

        if (await db.SalaryComponents.AnyAsync(c => c.Code == request.Code && c.Id != existingId, ct))
            errors.Add($"Code {request.Code} is already in use.");

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The salary component could not be saved.", errors);
    }

    private static void Apply(SalaryComponent component, SaveSalaryComponentRequest request)
    {
        component.Code = request.Code.Trim();
        component.Name = request.Name.Trim();
        component.ComponentType = (SalaryComponentType)request.ComponentType;
        component.CalculationType = (SalaryCalculationType)request.CalculationType;
        component.DefaultValue = request.DefaultValue;
        component.IsEpfLiable = request.IsEpfLiable;
        component.AffectsGross = request.AffectsGross;
        component.IsActive = request.IsActive;
    }
}

public sealed class HolidayService(IApplicationDbContext db, IActivityLogger activity) : IHolidayService
{
    public async Task<IReadOnlyList<HolidayDto>> GetAsync(int year, CancellationToken ct = default)
        => await db.Holidays
            .AsNoTracking()
            .Where(h => h.HolidayDate.Year == year)
            .OrderBy(h => h.HolidayDate)
            .Select(h => new HolidayDto(h.Id, h.HolidayDate, h.Name, h.IsPaid))
            .ToListAsync(ct);

    public async Task<Result<long>> CreateAsync(SaveHolidayRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return Result<long>.Fail("VALIDATION_FAILED", "A holiday name is required.");

        if (await db.Holidays.AnyAsync(h => h.HolidayDate == request.HolidayDate, ct))
        {
            return Result<long>.Fail("DUPLICATE",
                $"A holiday is already recorded for {request.HolidayDate:yyyy-MM-dd}.");
        }

        var holiday = new Holiday
        {
            HolidayDate = request.HolidayDate,
            Name = request.Name.Trim(),
            IsPaid = request.IsPaid
        };

        db.Holidays.Add(holiday);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("HOLIDAY_CREATED", nameof(Holiday), holiday.Id, null, holiday.Name, ct);
        return Result<long>.Success(holiday.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveHolidayRequest request, CancellationToken ct = default)
    {
        var holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (holiday is null) return Result.Fail("NOT_FOUND", "Holiday not found.");

        if (string.IsNullOrWhiteSpace(request.Name))
            return Result.Fail("VALIDATION_FAILED", "A holiday name is required.");

        if (await db.Holidays.AnyAsync(h => h.HolidayDate == request.HolidayDate && h.Id != id, ct))
        {
            return Result.Fail("DUPLICATE",
                $"A holiday is already recorded for {request.HolidayDate:yyyy-MM-dd}.");
        }

        holiday.HolidayDate = request.HolidayDate;
        holiday.Name = request.Name.Trim();
        holiday.IsPaid = request.IsPaid;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("HOLIDAY_UPDATED", nameof(Holiday), holiday.Id, null, holiday.Name, ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (holiday is null) return Result.Fail("NOT_FOUND", "Holiday not found.");

        db.Holidays.Remove(holiday);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("HOLIDAY_DELETED", nameof(Holiday), id, null, holiday.Name, ct);
        return Result.Success();
    }
}
