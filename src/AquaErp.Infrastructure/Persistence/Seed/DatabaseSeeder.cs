using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Entities.Accounting;
using AquaErp.Domain.Entities.Hr;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Entities.Security;
using AquaErp.Domain.Enums;
using AquaErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AquaErp.Infrastructure.Persistence.Seed;

/// <summary>
/// Brings a fresh database to a state where someone can sign in and post a document.
///
/// Every step is idempotent, so this runs on every startup and fills in whatever a new release
/// added without touching what is already configured.
/// </summary>
public sealed class DatabaseSeeder(
    AquaErpDbContext db,
    IPasswordHasher passwordHasher,
    IDateTimeProvider clock,
    ILogger<DatabaseSeeder> logger)
{
    /// <summary>Changed on first sign-in; the account is flagged to force it.</summary>
    private const string DefaultAdminPassword = "Admin@123";

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await MenuSeeder.SeedAsync(db, ct);
        await ChartOfAccountsSeeder.SeedAsync(db, ct);
        await SeedCompanyAsync(ct);
        await SeedDocumentNumberingAsync(ct);
        await SeedFiscalPeriodsAsync(ct);
        await SeedLookupsAsync(ct);
        await SeedSalaryComponentsAsync(ct);
        await SeedApprovalLevelsAsync(ct);
        await SeedAdministratorAsync(ct);

        logger.LogInformation("Database seeding completed.");
    }

    private async Task SeedCompanyAsync(CancellationToken ct)
    {
        if (await db.Companies.AnyAsync(ct)) return;

        db.Companies.Add(new Company
        {
            Name = "Water Bottling Factory",
            CurrencyCode = "LKR",
            CurrencySymbol = "Rs.",
            PostToGl = true,
            BlockOnMissingGlMapping = true,
            StandardWorkHoursPerDay = 8
        });

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedDocumentNumberingAsync(CancellationToken ct)
    {
        var configured = await db.DocumentNumberSetups.Select(d => d.TransactionType).ToListAsync(ct);

        var missing = Enum.GetValues<TransactionTypeCode>()
            .Where(t => !configured.Contains(t))
            .Select(t => new DocumentNumberSetup
            {
                TransactionType = t,
                Prefix = DocumentNumberService.DefaultPrefix(t),
                NextNumber = 1,
                NumberLength = 6,
                IncludeYear = true,
                Separator = "-"
            })
            .ToList();

        if (missing.Count == 0) return;

        db.DocumentNumberSetups.AddRange(missing);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Opens periods for the current year and the next. Without an open period the very first
    /// document would fail to post, which is exactly the sort of first-run trap worth avoiding.
    /// </summary>
    private async Task SeedFiscalPeriodsAsync(CancellationToken ct)
    {
        var year = clock.Today.Year;

        for (var y = year; y <= year + 1; y++)
        {
            var existing = await db.FiscalPeriods.Where(p => p.Year == y).Select(p => p.Month).ToListAsync(ct);
            var toAdd = Enumerable.Range(1, 12)
                .Where(m => !existing.Contains(m))
                .Select(m => new FiscalPeriod
                {
                    Year = y,
                    Month = m,
                    StartDate = new DateOnly(y, m, 1),
                    EndDate = new DateOnly(y, m, DateTime.DaysInMonth(y, m)),
                    Status = FiscalPeriodStatus.Open
                })
                .ToList();

            if (toAdd.Count > 0) db.FiscalPeriods.AddRange(toAdd);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedLookupsAsync(CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(ct))
        {
            db.Units.AddRange(
                new Unit { Code = "PCS", Name = "Pieces", DecimalPlaces = 0 },
                new Unit { Code = "BTL", Name = "Bottles", DecimalPlaces = 0 },
                new Unit { Code = "CASE", Name = "Cases", DecimalPlaces = 0 },
                new Unit { Code = "L", Name = "Litres", DecimalPlaces = 3 },
                new Unit { Code = "KG", Name = "Kilograms", DecimalPlaces = 3 },
                new Unit { Code = "ROLL", Name = "Rolls", DecimalPlaces = 0 },
                new Unit { Code = "BAG", Name = "Bags", DecimalPlaces = 0 });
        }

        if (!await db.ItemCategories.AnyAsync(ct))
        {
            db.ItemCategories.AddRange(
                new ItemCategory { Code = "PREFORM", Name = "Preforms and Bottles" },
                new ItemCategory { Code = "CAP", Name = "Caps and Closures" },
                new ItemCategory { Code = "LABEL", Name = "Labels and Shrink Film" },
                new ItemCategory { Code = "CHEM", Name = "Treatment Chemicals" },
                new ItemCategory { Code = "FG", Name = "Finished Goods" },
                new ItemCategory { Code = "CONS", Name = "Consumables" },
                new ItemCategory { Code = "SPARE", Name = "Machine Spares" });
        }

        if (!await db.TaxCodes.AnyAsync(ct))
        {
            db.TaxCodes.AddRange(
                new TaxCode { Code = "NIL", Name = "No Tax", Rate = 0 },
                new TaxCode { Code = "VAT18", Name = "VAT 18 percent", Rate = 18 },
                new TaxCode { Code = "SSCL", Name = "Social Security Levy 2.5 percent", Rate = 2.5m });
        }

        if (!await db.PaymentTerms.AnyAsync(ct))
        {
            db.PaymentTerms.AddRange(
                new PaymentTerm { Code = "CASH", Name = "Cash on Delivery", CreditDays = 0 },
                new PaymentTerm { Code = "NET7", Name = "Net 7 Days", CreditDays = 7 },
                new PaymentTerm { Code = "NET30", Name = "Net 30 Days", CreditDays = 30 },
                new PaymentTerm { Code = "NET60", Name = "Net 60 Days", CreditDays = 60 });
        }

        if (!await db.DamageReasons.AnyAsync(ct))
        {
            db.DamageReasons.AddRange(
                new DamageReason { Code = "BREAK", Name = "Breakage in Handling" },
                new DamageReason { Code = "EXPIRY", Name = "Expired Stock" },
                new DamageReason { Code = "CONTAM", Name = "Contamination" },
                new DamageReason { Code = "LEAK", Name = "Leakage" },
                new DamageReason { Code = "QC", Name = "Failed Quality Check" },
                new DamageReason { Code = "PROD", Name = "Production Line Loss" });
        }

        if (!await db.AdjustmentReasons.AnyAsync(ct))
        {
            db.AdjustmentReasons.AddRange(
                new AdjustmentReason { Code = "COUNT", Name = "Physical Count Variance" },
                new AdjustmentReason { Code = "OPEN", Name = "Opening Balance" },
                new AdjustmentReason { Code = "CORR", Name = "Data Entry Correction" },
                new AdjustmentReason { Code = "SAMPLE", Name = "Samples Issued" });
        }

        if (!await db.Departments.AnyAsync(ct))
        {
            db.Departments.AddRange(
                new Department { Code = "PROD", Name = "Production" },
                new Department { Code = "QC", Name = "Quality Control" },
                new Department { Code = "STORE", Name = "Stores" },
                new Department { Code = "ADMIN", Name = "Administration" },
                new Department { Code = "SALES", Name = "Sales and Distribution" },
                new Department { Code = "MAINT", Name = "Maintenance" });
        }

        if (!await db.Designations.AnyAsync(ct))
        {
            db.Designations.AddRange(
                new Designation { Code = "MGR", Name = "Manager" },
                new Designation { Code = "SUP", Name = "Supervisor" },
                new Designation { Code = "OPR", Name = "Machine Operator" },
                new Designation { Code = "HELP", Name = "Helper" },
                new Designation { Code = "DRV", Name = "Driver" },
                new Designation { Code = "CLERK", Name = "Clerk" });
        }

        await db.SaveChangesAsync(ct);

        // Expense types point at their own GL account, so an expense voucher needs no slot lookup.
        if (!await db.ExpenseTypes.AnyAsync(ct))
        {
            var accounts = await db.ChartOfAccounts
                .Where(a => a.AccountCode.StartsWith("6"))
                .ToDictionaryAsync(a => a.AccountCode, a => a.Id, ct);

            long? Account(string code) => accounts.TryGetValue(code, out var id) ? id : null;

            db.ExpenseTypes.AddRange(
                new ExpenseType { Code = "ELEC", Name = "Electricity and Water", GlAccountId = Account("6200") },
                new ExpenseType { Code = "FUEL", Name = "Fuel and Transport", GlAccountId = Account("6210") },
                new ExpenseType { Code = "REPAIR", Name = "Repairs and Maintenance", GlAccountId = Account("6220") },
                new ExpenseType { Code = "RENT", Name = "Rent and Rates", GlAccountId = Account("6230") },
                new ExpenseType { Code = "MISC", Name = "General Expenses", GlAccountId = Account("6900") });

            await db.SaveChangesAsync(ct);
        }
    }

    private async Task SeedSalaryComponentsAsync(CancellationToken ct)
    {
        if (await db.SalaryComponents.AnyAsync(ct)) return;

        db.SalaryComponents.AddRange(
            new SalaryComponent
            {
                Code = "ATT_ALW", Name = "Attendance Allowance",
                ComponentType = SalaryComponentType.Allowance,
                CalculationType = SalaryCalculationType.FixedAmount,
                IsEpfLiable = false, AffectsGross = true
            },
            new SalaryComponent
            {
                Code = "COST_ALW", Name = "Cost of Living Allowance",
                ComponentType = SalaryComponentType.Allowance,
                CalculationType = SalaryCalculationType.FixedAmount,
                // Budgetary relief style allowances are part of the EPF base in Sri Lanka.
                IsEpfLiable = true, AffectsGross = true
            },
            new SalaryComponent
            {
                Code = "TRANSPORT", Name = "Transport Allowance",
                ComponentType = SalaryComponentType.Allowance,
                CalculationType = SalaryCalculationType.FixedAmount,
                IsEpfLiable = false, AffectsGross = true
            },
            new SalaryComponent
            {
                Code = "ADVANCE", Name = "Salary Advance Recovery",
                ComponentType = SalaryComponentType.Deduction,
                CalculationType = SalaryCalculationType.FixedAmount,
                IsEpfLiable = false, AffectsGross = false
            },
            new SalaryComponent
            {
                Code = "LOAN", Name = "Staff Loan Recovery",
                ComponentType = SalaryComponentType.Deduction,
                CalculationType = SalaryCalculationType.FixedAmount,
                IsEpfLiable = false, AffectsGross = false
            },
            new SalaryComponent
            {
                Code = "NOPAY", Name = "No Pay Deduction",
                ComponentType = SalaryComponentType.Deduction,
                CalculationType = SalaryCalculationType.FixedAmount,
                IsEpfLiable = false, AffectsGross = false
            });

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedApprovalLevelsAsync(CancellationToken ct)
    {
        if (await db.ApprovalLevels.AnyAsync(ct)) return;

        db.ApprovalLevels.AddRange(
            new ApprovalLevel { Code = "L1", Name = "Level 1 - Supervisor", Description = "First line check" },
            new ApprovalLevel { Code = "L2", Name = "Level 2 - Department Manager", Description = "Departmental sign off" },
            new ApprovalLevel { Code = "L3", Name = "Level 3 - Finance Manager", Description = "Financial sign off" },
            new ApprovalLevel { Code = "L4", Name = "Level 4 - General Manager", Description = "Final authority" });

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Creates the administrator group and account. The group carries IsAdministrator, so it
    /// needs no privilege rows and cannot be locked out of the access screens by mistake.
    /// </summary>
    private async Task SeedAdministratorAsync(CancellationToken ct)
    {
        var adminGroup = await db.UserGroups.FirstOrDefaultAsync(g => g.IsAdministrator, ct);

        if (adminGroup is null)
        {
            adminGroup = new UserGroup
            {
                Code = "ADMIN",
                Name = "Administrator",
                Description = "Unrestricted access to every page and action.",
                IsAdministrator = true,
                IsSystemGroup = true,
                IsActive = true
            };
            db.UserGroups.Add(adminGroup);
            await db.SaveChangesAsync(ct);
        }

        // A couple of starter groups so the access matrix has something to demonstrate.
        foreach (var (code, name, description) in new[]
                 {
                     ("STORES", "Stores Officer", "Receiving, returns, damage and stock enquiry."),
                     ("ACCOUNTS", "Accounts Officer", "Invoices, payments, expenses and reports."),
                     ("HR", "HR Officer", "Staff, attendance and salary processing.")
                 })
        {
            if (!await db.UserGroups.AnyAsync(g => g.Code == code, ct))
            {
                db.UserGroups.Add(new UserGroup
                {
                    Code = code, Name = name, Description = description, IsActive = true
                });
            }
        }

        await db.SaveChangesAsync(ct);

        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username == "admin", ct)) return;

        db.Users.Add(new User
        {
            UserCode = "ADM001",
            Username = "admin",
            FullName = "System Administrator",
            PasswordHash = passwordHasher.Hash(DefaultAdminPassword),
            UserGroupId = adminGroup.Id,
            IsActive = true,
            MustChangePassword = true
        });

        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Created default administrator 'admin' with the initial password '{Password}'. " +
            "The account is flagged to require a password change on first sign in.",
            DefaultAdminPassword);
    }
}
