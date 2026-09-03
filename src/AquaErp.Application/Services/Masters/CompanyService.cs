using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Masters;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Masters;

public interface ICompanyService
{
    Task<CompanyDto?> GetAsync(CancellationToken ct = default);
    Task<Result> UpdateAsync(SaveCompanyRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentNumberSetupDto>> GetNumberingAsync(CancellationToken ct = default);
    Task<Result> UpdateNumberingAsync(long id, SaveDocumentNumberSetupRequest request, CancellationToken ct = default);
}

/// <summary>
/// Company settings and document numbering. Both are installation wide, so there is a single
/// company row rather than a list.
/// </summary>
public sealed class CompanyService(
    IApplicationDbContext db,
    IActivityLogger activity,
    IDateTimeProvider clock) : ICompanyService
{
    public async Task<CompanyDto?> GetAsync(CancellationToken ct = default)
        => await db.Companies
            .AsNoTracking()
            .Select(c => new CompanyDto(
                c.Id, c.Name, c.RegistrationNo, c.TaxNo, c.Address, c.Phone, c.Email,
                c.CurrencyCode, c.CurrencySymbol, c.PostToGl, c.BlockOnMissingGlMapping,
                c.StandardWorkHoursPerDay))
            .FirstOrDefaultAsync(ct);

    public async Task<Result> UpdateAsync(SaveCompanyRequest request, CancellationToken ct = default)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Name)) errors.Add("A company name is required.");
        if (string.IsNullOrWhiteSpace(request.CurrencyCode)) errors.Add("A currency code is required.");
        if (request.StandardWorkHoursPerDay is < 1 or > 24)
            errors.Add("Standard working hours must be between 1 and 24.");

        if (errors.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The company settings could not be saved.", errors);
        }

        var company = await db.Companies.FirstOrDefaultAsync(ct);
        if (company is null)
        {
            company = new Company();
            db.Companies.Add(company);
        }

        company.Name = request.Name.Trim();
        company.RegistrationNo = request.RegistrationNo;
        company.TaxNo = request.TaxNo;
        company.Address = request.Address;
        company.Phone = request.Phone;
        company.Email = request.Email;
        company.CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant();
        company.CurrencySymbol = request.CurrencySymbol;
        company.PostToGl = request.PostToGl;
        company.BlockOnMissingGlMapping = request.BlockOnMissingGlMapping;
        company.StandardWorkHoursPerDay = request.StandardWorkHoursPerDay;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("COMPANY_UPDATED", nameof(Company), company.Id, null, null, ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<DocumentNumberSetupDto>> GetNumberingAsync(CancellationToken ct = default)
    {
        var setups = await db.DocumentNumberSetups
            .AsNoTracking()
            .OrderBy(d => d.TransactionType)
            .ToListAsync(ct);

        var year = clock.Today.Year;

        return setups
            .Select(s => new DocumentNumberSetupDto(
                s.Id, (int)s.TransactionType, s.TransactionType.ToString(),
                s.Prefix, s.NextNumber, s.NumberLength, s.IncludeYear, s.Separator,
                Preview(s, year)))
            .ToList();
    }

    public async Task<Result> UpdateNumberingAsync(
        long id, SaveDocumentNumberSetupRequest request, CancellationToken ct = default)
    {
        var setup = await db.DocumentNumberSetups.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (setup is null) return Result.Fail("NOT_FOUND", "Document numbering setup not found.");

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Prefix)) errors.Add("A prefix is required.");
        if (request.NumberLength is < 1 or > 12) errors.Add("The number length must be between 1 and 12.");
        if (request.NextNumber < 1) errors.Add("The next number must be at least 1.");

        // Winding the counter back would reissue numbers that already exist on documents.
        if (request.NextNumber < setup.NextNumber)
        {
            errors.Add(
                $"The next number cannot be lowered below {setup.NextNumber}, or numbers already issued would repeat.");
        }

        if (errors.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The numbering setup could not be saved.", errors);
        }

        setup.Prefix = request.Prefix.Trim().ToUpperInvariant();
        setup.NextNumber = request.NextNumber;
        setup.NumberLength = request.NumberLength;
        setup.IncludeYear = request.IncludeYear;
        setup.Separator = request.Separator;

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("NUMBERING_UPDATED", nameof(DocumentNumberSetup), setup.Id,
            setup.TransactionType.ToString(), Preview(setup, clock.Today.Year), ct);

        return Result.Success();
    }

    /// <summary>Shows what the next number will look like, so the effect of a change is obvious.</summary>
    private static string Preview(DocumentNumberSetup setup, int year)
    {
        var separator = setup.Separator ?? string.Empty;
        var numberPart = setup.NextNumber.ToString().PadLeft(setup.NumberLength, '0');

        return setup.IncludeYear
            ? $"{setup.Prefix}{separator}{year}{separator}{numberPart}"
            : $"{setup.Prefix}{separator}{numberPart}";
    }
}
