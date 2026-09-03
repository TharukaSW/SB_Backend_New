using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Masters;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Masters;

public interface ISupplierService
{
    Task<PagedResult<SupplierListDto>> GetPagedAsync(QueryParameters query, CancellationToken ct = default);
    Task<SupplierDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveSupplierRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveSupplierRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default);
    Task<Result> SavePricesAsync(long id, IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct = default);
    /// <summary>Agreed price for an item on a date, so a purchase order can default its price.</summary>
    Task<decimal?> GetAgreedPriceAsync(long supplierId, long itemId, DateOnly onDate, CancellationToken ct = default);
}

public interface ICustomerService
{
    Task<PagedResult<CustomerListDto>> GetPagedAsync(QueryParameters query, CancellationToken ct = default);
    Task<CustomerDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveCustomerRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveCustomerRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default);
    Task<Result> SavePricesAsync(long id, IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct = default);
    Task<decimal?> GetAgreedPriceAsync(long customerId, long itemId, DateOnly onDate, CancellationToken ct = default);
}

public sealed class SupplierService(IApplicationDbContext db, IActivityLogger activity) : ISupplierService
{
    public async Task<PagedResult<SupplierListDto>> GetPagedAsync(
        QueryParameters query, CancellationToken ct = default)
    {
        var source = db.Suppliers.AsNoTracking();

        if (query.IsActive is { } active) source = source.Where(s => s.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(s =>
                s.SupplierCode.Contains(term) ||
                s.SupplierName.Contains(term) ||
                (s.Phone != null && s.Phone.Contains(term)) ||
                (s.ContactPerson != null && s.ContactPerson.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(s => s.SupplierName)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(s => new SupplierListDto(
                s.Id, s.SupplierCode, s.SupplierName, s.ContactPerson, s.Phone, s.Email,
                s.PaymentTerm != null ? s.PaymentTerm.Name : null,
                s.CreditLimit, s.CreditDays,
                // Unsettled purchase invoices are what the supplier is actually owed.
                db.Invoices
                    .Where(i => i.InvoiceType == InvoiceType.Purchase
                                && i.PartyType == PartyType.Supplier
                                && i.PartyId == s.Id
                                && i.Status != DocumentStatus.Cancelled)
                    .Sum(i => i.NetTotal - i.PaidAmount),
                s.IsActive))
            .ToListAsync(ct);

        return PagedResult<SupplierListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<SupplierDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Suppliers
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new SupplierDetailDto(
                s.Id, s.SupplierCode, s.SupplierName, s.ContactPerson, s.Phone, s.Mobile, s.Email,
                s.Address, s.TaxNo, s.BusinessRegNo,
                s.PaymentTermId, s.PaymentTerm != null ? s.PaymentTerm.Name : null,
                s.CreditLimit, s.CreditDays, s.BankName, s.BankAccountNo, s.IsActive,
                db.Invoices
                    .Where(i => i.InvoiceType == InvoiceType.Purchase
                                && i.PartyType == PartyType.Supplier
                                && i.PartyId == s.Id
                                && i.Status != DocumentStatus.Cancelled)
                    .Sum(i => i.NetTotal - i.PaidAmount),
                s.ItemPrices.OrderBy(p => p.Item.ItemName).Select(p => new PartyItemPriceDto(
                    p.Id, p.ItemId, p.Item.ItemCode, p.Item.ItemName,
                    p.UnitPrice, p.EffectiveFrom, p.EffectiveTo, p.IsActive)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(SaveSupplierRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var supplier = new Supplier();
        Apply(supplier, request);

        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SUPPLIER_CREATED", nameof(Supplier), supplier.Id, supplier.SupplierCode, ct: ct);
        return Result<long>.Success(supplier.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveSupplierRequest request, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null) return Result.Fail("NOT_FOUND", "Supplier not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        Apply(supplier, request);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SUPPLIER_UPDATED", nameof(Supplier), supplier.Id, supplier.SupplierCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null) return Result.Fail("NOT_FOUND", "Supplier not found.");

        if (await db.PurchaseOrders.AnyAsync(p => p.SupplierId == id, ct)
            || await db.Grns.AnyAsync(g => g.SupplierId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This supplier has transactions and cannot be deleted. Mark them inactive instead.");
        }

        db.Suppliers.Remove(supplier);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("SUPPLIER_DELETED", nameof(Supplier), supplier.Id, supplier.SupplierCode, ct: ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default)
    {
        var source = db.Suppliers.AsNoTracking().Where(s => s.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            source = source.Where(s => s.SupplierCode.Contains(term) || s.SupplierName.Contains(term));
        }

        return await source
            .OrderBy(s => s.SupplierName).Take(50)
            .Select(s => new LookupDto(s.Id, s.SupplierCode, s.SupplierName))
            .ToListAsync(ct);
    }

    public async Task<Result> SavePricesAsync(
        long id, IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct = default)
    {
        var supplier = await db.Suppliers
            .Include(s => s.ItemPrices)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (supplier is null) return Result.Fail("NOT_FOUND", "Supplier not found.");

        // Two prices for the same item on the same day would make lookup ambiguous.
        var duplicates = prices
            .GroupBy(p => new { p.ItemId, p.EffectiveFrom })
            .Where(g => g.Count() > 1)
            .Select(g => $"Item {g.Key.ItemId} has more than one price effective {g.Key.EffectiveFrom:yyyy-MM-dd}.")
            .ToList();

        if (duplicates.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The price list could not be saved.", duplicates);
        }

        db.SupplierItemPrices.RemoveRange(supplier.ItemPrices);
        supplier.ItemPrices.Clear();

        foreach (var price in prices)
        {
            supplier.ItemPrices.Add(new SupplierItemPrice
            {
                ItemId = price.ItemId,
                UnitPrice = price.UnitPrice,
                EffectiveFrom = price.EffectiveFrom,
                EffectiveTo = price.EffectiveTo,
                IsActive = price.IsActive
            });
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("SUPPLIER_PRICES_SAVED", nameof(Supplier), id, supplier.SupplierCode, ct: ct);
        return Result.Success();
    }

    public async Task<decimal?> GetAgreedPriceAsync(
        long supplierId, long itemId, DateOnly onDate, CancellationToken ct = default)
        => await db.SupplierItemPrices
            .AsNoTracking()
            .Where(p => p.SupplierId == supplierId && p.ItemId == itemId && p.IsActive
                        && p.EffectiveFrom <= onDate
                        && (p.EffectiveTo == null || p.EffectiveTo >= onDate))
            // Most recently effective wins when windows overlap.
            .OrderByDescending(p => p.EffectiveFrom)
            .Select(p => (decimal?)p.UnitPrice)
            .FirstOrDefaultAsync(ct);

    private async Task<Result> ValidateAsync(SaveSupplierRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.SupplierCode)) errors.Add("A supplier code is required.");
        if (string.IsNullOrWhiteSpace(request.SupplierName)) errors.Add("A supplier name is required.");
        if (request.CreditLimit < 0) errors.Add("The credit limit cannot be negative.");
        if (request.CreditDays < 0) errors.Add("Credit days cannot be negative.");

        if (await db.Suppliers.IgnoreQueryFilters()
                .AnyAsync(s => s.SupplierCode == request.SupplierCode && s.Id != existingId && !s.IsDeleted, ct))
        {
            errors.Add($"Supplier code {request.SupplierCode} is already in use.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The supplier could not be saved.", errors);
    }

    private static void Apply(Supplier supplier, SaveSupplierRequest request)
    {
        supplier.SupplierCode = request.SupplierCode.Trim();
        supplier.SupplierName = request.SupplierName.Trim();
        supplier.ContactPerson = request.ContactPerson;
        supplier.Phone = request.Phone;
        supplier.Mobile = request.Mobile;
        supplier.Email = request.Email;
        supplier.Address = request.Address;
        supplier.TaxNo = request.TaxNo;
        supplier.BusinessRegNo = request.BusinessRegNo;
        supplier.PaymentTermId = request.PaymentTermId;
        supplier.CreditLimit = request.CreditLimit;
        supplier.CreditDays = request.CreditDays;
        supplier.BankName = request.BankName;
        supplier.BankAccountNo = request.BankAccountNo;
        supplier.IsActive = request.IsActive;
    }
}

public sealed class CustomerService(IApplicationDbContext db, IActivityLogger activity) : ICustomerService
{
    public async Task<PagedResult<CustomerListDto>> GetPagedAsync(
        QueryParameters query, CancellationToken ct = default)
    {
        var source = db.Customers.AsNoTracking();

        if (query.IsActive is { } active) source = source.Where(c => c.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(c =>
                c.CustomerCode.Contains(term) ||
                c.CustomerName.Contains(term) ||
                (c.Phone != null && c.Phone.Contains(term)) ||
                (c.RouteName != null && c.RouteName.Contains(term)));
        }

        var total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(c => c.CustomerName)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(c => new CustomerListDto(
                c.Id, c.CustomerCode, c.CustomerName, c.ContactPerson, c.Phone, c.RouteName,
                c.CreditLimit, c.CreditDays, c.ContainerBalance,
                db.Invoices
                    .Where(i => i.InvoiceType == InvoiceType.Sales
                                && i.PartyType == PartyType.Customer
                                && i.PartyId == c.Id
                                && i.Status != DocumentStatus.Cancelled)
                    .Sum(i => i.NetTotal - i.PaidAmount),
                c.IsActive))
            .ToListAsync(ct);

        return PagedResult<CustomerListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<CustomerDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await db.Customers
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CustomerDetailDto(
                c.Id, c.CustomerCode, c.CustomerName, c.ContactPerson, c.Phone, c.Mobile, c.Email,
                c.Address, c.DeliveryAddress, c.TaxNo, c.RouteName,
                c.PaymentTermId, c.PaymentTerm != null ? c.PaymentTerm.Name : null,
                c.CreditLimit, c.CreditDays, c.ContainerBalance, c.IsActive,
                db.Invoices
                    .Where(i => i.InvoiceType == InvoiceType.Sales
                                && i.PartyType == PartyType.Customer
                                && i.PartyId == c.Id
                                && i.Status != DocumentStatus.Cancelled)
                    .Sum(i => i.NetTotal - i.PaidAmount),
                c.ItemPrices.OrderBy(p => p.Item.ItemName).Select(p => new PartyItemPriceDto(
                    p.Id, p.ItemId, p.Item.ItemCode, p.Item.ItemName,
                    p.UnitPrice, p.EffectiveFrom, p.EffectiveTo, p.IsActive)).ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(SaveCustomerRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var customer = new Customer();
        Apply(customer, request);

        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("CUSTOMER_CREATED", nameof(Customer), customer.Id, customer.CustomerCode, ct: ct);
        return Result<long>.Success(customer.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveCustomerRequest request, CancellationToken ct = default)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return Result.Fail("NOT_FOUND", "Customer not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        Apply(customer, request);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("CUSTOMER_UPDATED", nameof(Customer), customer.Id, customer.CustomerCode, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return Result.Fail("NOT_FOUND", "Customer not found.");

        if (await db.SalesOrders.AnyAsync(s => s.CustomerId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This customer has transactions and cannot be deleted. Mark them inactive instead.");
        }

        db.Customers.Remove(customer);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("CUSTOMER_DELETED", nameof(Customer), customer.Id, customer.CustomerCode, ct: ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, CancellationToken ct = default)
    {
        var source = db.Customers.AsNoTracking().Where(c => c.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            source = source.Where(c => c.CustomerCode.Contains(term) || c.CustomerName.Contains(term));
        }

        return await source
            .OrderBy(c => c.CustomerName).Take(50)
            .Select(c => new LookupDto(c.Id, c.CustomerCode, c.CustomerName))
            .ToListAsync(ct);
    }

    public async Task<Result> SavePricesAsync(
        long id, IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct = default)
    {
        var customer = await db.Customers
            .Include(c => c.ItemPrices)
            .FirstOrDefaultAsync(c => c.Id == id, ct);

        if (customer is null) return Result.Fail("NOT_FOUND", "Customer not found.");

        var duplicates = prices
            .GroupBy(p => new { p.ItemId, p.EffectiveFrom })
            .Where(g => g.Count() > 1)
            .Select(g => $"Item {g.Key.ItemId} has more than one price effective {g.Key.EffectiveFrom:yyyy-MM-dd}.")
            .ToList();

        if (duplicates.Count > 0)
        {
            return Result.Fail("VALIDATION_FAILED", "The price list could not be saved.", duplicates);
        }

        db.CustomerItemPrices.RemoveRange(customer.ItemPrices);
        customer.ItemPrices.Clear();

        foreach (var price in prices)
        {
            customer.ItemPrices.Add(new CustomerItemPrice
            {
                ItemId = price.ItemId,
                UnitPrice = price.UnitPrice,
                EffectiveFrom = price.EffectiveFrom,
                EffectiveTo = price.EffectiveTo,
                IsActive = price.IsActive
            });
        }

        await db.SaveChangesAsync(ct);
        await activity.LogAsync("CUSTOMER_PRICES_SAVED", nameof(Customer), id, customer.CustomerCode, ct: ct);
        return Result.Success();
    }

    public async Task<decimal?> GetAgreedPriceAsync(
        long customerId, long itemId, DateOnly onDate, CancellationToken ct = default)
        => await db.CustomerItemPrices
            .AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.ItemId == itemId && p.IsActive
                        && p.EffectiveFrom <= onDate
                        && (p.EffectiveTo == null || p.EffectiveTo >= onDate))
            .OrderByDescending(p => p.EffectiveFrom)
            .Select(p => (decimal?)p.UnitPrice)
            .FirstOrDefaultAsync(ct);

    private async Task<Result> ValidateAsync(SaveCustomerRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.CustomerCode)) errors.Add("A customer code is required.");
        if (string.IsNullOrWhiteSpace(request.CustomerName)) errors.Add("A customer name is required.");
        if (request.CreditLimit < 0) errors.Add("The credit limit cannot be negative.");
        if (request.CreditDays < 0) errors.Add("Credit days cannot be negative.");

        if (await db.Customers.IgnoreQueryFilters()
                .AnyAsync(c => c.CustomerCode == request.CustomerCode && c.Id != existingId && !c.IsDeleted, ct))
        {
            errors.Add($"Customer code {request.CustomerCode} is already in use.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The customer could not be saved.", errors);
    }

    private static void Apply(Customer customer, SaveCustomerRequest request)
    {
        customer.CustomerCode = request.CustomerCode.Trim();
        customer.CustomerName = request.CustomerName.Trim();
        customer.ContactPerson = request.ContactPerson;
        customer.Phone = request.Phone;
        customer.Mobile = request.Mobile;
        customer.Email = request.Email;
        customer.Address = request.Address;
        customer.DeliveryAddress = request.DeliveryAddress;
        customer.TaxNo = request.TaxNo;
        customer.RouteName = request.RouteName;
        customer.PaymentTermId = request.PaymentTermId;
        customer.CreditLimit = request.CreditLimit;
        customer.CreditDays = request.CreditDays;
        customer.IsActive = request.IsActive;
    }
}
