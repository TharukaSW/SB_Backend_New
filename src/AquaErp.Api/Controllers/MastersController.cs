using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Masters;
using AquaErp.Application.Services.Masters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

[ApiController]
[Route("api/items")]
[Authorize]
public sealed class ItemsController(IItemService items) : ControllerBase
{
    [HttpGet]
    [RequirePermission("ITEM")]
    public async Task<IActionResult> Get([FromQuery] ItemQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await items.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("ITEM")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var item = await items.GetByIdAsync(id, ct);
        return item is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Item not found."))
            : Ok(ApiResponse<ItemDetailDto>.Ok(item));
    }

    [HttpPost]
    [RequirePermission("ITEM", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveItemRequest request, CancellationToken ct)
        => (await items.CreateAsync(request, ct)).ToActionResult("Item created.");

    [HttpPut("{id:long}")]
    [RequirePermission("ITEM", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveItemRequest request, CancellationToken ct)
        => (await items.UpdateAsync(id, request, ct)).ToActionResult("Item updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("ITEM", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await items.DeleteAsync(id, ct)).ToActionResult("Item deleted.");

    /// <summary>Typeahead for document lines. Open to any signed in user, since every entry screen needs it.</summary>
    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup(
        [FromQuery] string? search, [FromQuery] int? itemType, [FromQuery] bool? purchasable,
        [FromQuery] bool? sellable, [FromQuery] bool? productionOnly, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(
            await items.LookupAsync(search, itemType, purchasable, sellable, productionOnly, ct)));

    [HttpGet("next-code")]
    [RequirePermission("ITEM", FormAction.Insert)]
    public async Task<IActionResult> NextCode([FromQuery] int itemType, CancellationToken ct)
        => Ok(ApiResponse<string>.Ok(await items.NextCodeAsync(itemType, ct)));
}

[ApiController]
[Route("api/suppliers")]
[Authorize]
public sealed class SuppliersController(ISupplierService suppliers) : ControllerBase
{
    [HttpGet]
    [RequirePermission("SUPPLIER")]
    public async Task<IActionResult> Get([FromQuery] QueryParameters query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await suppliers.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("SUPPLIER")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var supplier = await suppliers.GetByIdAsync(id, ct);
        return supplier is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Supplier not found."))
            : Ok(ApiResponse<SupplierDetailDto>.Ok(supplier));
    }

    [HttpPost]
    [RequirePermission("SUPPLIER", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveSupplierRequest request, CancellationToken ct)
        => (await suppliers.CreateAsync(request, ct)).ToActionResult("Supplier created.");

    [HttpPut("{id:long}")]
    [RequirePermission("SUPPLIER", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveSupplierRequest request, CancellationToken ct)
        => (await suppliers.UpdateAsync(id, request, ct)).ToActionResult("Supplier updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("SUPPLIER", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await suppliers.DeleteAsync(id, ct)).ToActionResult("Supplier deleted.");

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string? search, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await suppliers.LookupAsync(search, ct)));

    [HttpPut("{id:long}/prices")]
    [RequirePermission("SUPPLIER", FormAction.Modify)]
    public async Task<IActionResult> SavePrices(
        long id, [FromBody] IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct)
        => (await suppliers.SavePricesAsync(id, prices, ct)).ToActionResult("Price list saved.");

    /// <summary>Agreed price for an item on a date, used to default a purchase order line.</summary>
    [HttpGet("{id:long}/price")]
    public async Task<IActionResult> GetPrice(
        long id, [FromQuery] long itemId, [FromQuery] DateOnly? onDate, CancellationToken ct)
        => Ok(ApiResponse<decimal?>.Ok(
            await suppliers.GetAgreedPriceAsync(id, itemId, onDate ?? DateOnly.FromDateTime(DateTime.Today), ct)));
}

[ApiController]
[Route("api/customers")]
[Authorize]
public sealed class CustomersController(ICustomerService customers) : ControllerBase
{
    [HttpGet]
    [RequirePermission("CUSTOMER")]
    public async Task<IActionResult> Get([FromQuery] QueryParameters query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await customers.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("CUSTOMER")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var customer = await customers.GetByIdAsync(id, ct);
        return customer is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Customer not found."))
            : Ok(ApiResponse<CustomerDetailDto>.Ok(customer));
    }

    [HttpPost]
    [RequirePermission("CUSTOMER", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveCustomerRequest request, CancellationToken ct)
        => (await customers.CreateAsync(request, ct)).ToActionResult("Customer created.");

    [HttpPut("{id:long}")]
    [RequirePermission("CUSTOMER", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveCustomerRequest request, CancellationToken ct)
        => (await customers.UpdateAsync(id, request, ct)).ToActionResult("Customer updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("CUSTOMER", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await customers.DeleteAsync(id, ct)).ToActionResult("Customer deleted.");

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string? search, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await customers.LookupAsync(search, ct)));

    [HttpPut("{id:long}/prices")]
    [RequirePermission("CUSTOMER", FormAction.Modify)]
    public async Task<IActionResult> SavePrices(
        long id, [FromBody] IReadOnlyList<SavePartyItemPriceRequest> prices, CancellationToken ct)
        => (await customers.SavePricesAsync(id, prices, ct)).ToActionResult("Price list saved.");

    [HttpGet("{id:long}/price")]
    public async Task<IActionResult> GetPrice(
        long id, [FromQuery] long itemId, [FromQuery] DateOnly? onDate, CancellationToken ct)
        => Ok(ApiResponse<decimal?>.Ok(
            await customers.GetAgreedPriceAsync(id, itemId, onDate ?? DateOnly.FromDateTime(DateTime.Today), ct)));
}

/// <summary>
/// One controller for every code-and-name master. The kind travels in the route, which keeps
/// ten near-identical controllers from existing and lets a new lookup reuse the same screen.
/// </summary>
[ApiController]
[Route("api/lookups/{kind}")]
[Authorize]
public sealed class LookupsController(ILookupService lookups) : ControllerBase
{
    /// <summary>Maps each lookup kind to the form code that guards it.</summary>
    private static readonly Dictionary<LookupKind, string> FormCodes = new()
    {
        [LookupKind.Unit] = "UNIT",
        [LookupKind.ItemCategory] = "ITEM_CATEGORY",
        [LookupKind.Department] = "DEPARTMENT",
        [LookupKind.Designation] = "DESIGNATION",
        [LookupKind.PaymentTerm] = "PAYMENT_TERM",
        [LookupKind.TaxCode] = "TAX_CODE",
        [LookupKind.DamageReason] = "DAMAGE_REASON",
        [LookupKind.AdjustmentReason] = "ADJUSTMENT_REASON",
        [LookupKind.ExpenseType] = "EXPENSE_TYPE",
        [LookupKind.Bank] = "BANK"
    };

    [HttpGet]
    public async Task<IActionResult> Get(string kind, [FromQuery] QueryParameters query, CancellationToken ct)
    {
        if (!TryResolve(kind, out var resolved, out var error)) return error!;
        if (await Denied(resolved, FormAction.View, ct) is { } denied) return denied;

        return Ok(ApiResponse<object>.Ok(await lookups.GetPagedAsync(resolved, query, ct)));
    }

    /// <summary>Active records only, for dropdowns. Any signed in user may read these.</summary>
    [HttpGet("options")]
    public async Task<IActionResult> Options(string kind, CancellationToken ct)
    {
        if (!TryResolve(kind, out var resolved, out var error)) return error!;

        return Ok(ApiResponse<object>.Ok(await lookups.GetActiveAsync(resolved, ct)));
    }

    [HttpPost]
    public async Task<IActionResult> Create(string kind, SaveLookupRequest request, CancellationToken ct)
    {
        if (!TryResolve(kind, out var resolved, out var error)) return error!;
        if (await Denied(resolved, FormAction.Insert, ct) is { } denied) return denied;

        return (await lookups.CreateAsync(resolved, request, ct)).ToActionResult("Record created.");
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(string kind, long id, SaveLookupRequest request, CancellationToken ct)
    {
        if (!TryResolve(kind, out var resolved, out var error)) return error!;
        if (await Denied(resolved, FormAction.Modify, ct) is { } denied) return denied;

        return (await lookups.UpdateAsync(resolved, id, request, ct)).ToActionResult("Record updated.");
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(string kind, long id, CancellationToken ct)
    {
        if (!TryResolve(kind, out var resolved, out var error)) return error!;
        if (await Denied(resolved, FormAction.Delete, ct) is { } denied) return denied;

        return (await lookups.DeleteAsync(resolved, id, ct)).ToActionResult("Record deleted.");
    }

    private bool TryResolve(string kind, out LookupKind resolved, out IActionResult? error)
    {
        if (Enum.TryParse(kind, ignoreCase: true, out resolved))
        {
            error = null;
            return true;
        }

        error = NotFound(ApiResponse.Fail("UNKNOWN_LOOKUP",
            $"'{kind}' is not a recognised master. Expected one of: {string.Join(", ", Enum.GetNames<LookupKind>())}."));
        return false;
    }

    /// <summary>
    /// The permission attribute cannot be used here because the form code depends on the route
    /// value, so the same check runs explicitly against the same permission service.
    /// </summary>
    private async Task<IActionResult?> Denied(LookupKind kind, FormAction action, CancellationToken ct)
    {
        var currentUser = HttpContext.RequestServices
            .GetRequiredService<Application.Common.Interfaces.ICurrentUser>();

        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(ApiResponse.Fail("UNAUTHENTICATED", "You must be signed in."));
        }

        var permissions = HttpContext.RequestServices.GetRequiredService<IPermissionService>();

        if (await permissions.HasPermissionAsync(userId, FormCodes[kind], action, ct)) return null;

        return StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("FORBIDDEN",
            $"You do not have {action.ToString().ToLowerInvariant()} permission for {kind}."));
    }
}

[ApiController]
[Route("api/company")]
[Authorize]
public sealed class CompanyController(ICompanyService company) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var settings = await company.GetAsync(ct);
        return settings is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Company settings have not been configured."))
            : Ok(ApiResponse<CompanyDto>.Ok(settings));
    }

    [HttpPut]
    [RequirePermission("COMPANY", FormAction.Modify)]
    public async Task<IActionResult> Update(SaveCompanyRequest request, CancellationToken ct)
        => (await company.UpdateAsync(request, ct)).ToActionResult("Company settings saved.");

    [HttpGet("numbering")]
    [RequirePermission("DOC_NUMBERING")]
    public async Task<IActionResult> GetNumbering(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await company.GetNumberingAsync(ct)));

    [HttpPut("numbering/{id:long}")]
    [RequirePermission("DOC_NUMBERING", FormAction.Modify)]
    public async Task<IActionResult> UpdateNumbering(
        long id, SaveDocumentNumberSetupRequest request, CancellationToken ct)
        => (await company.UpdateNumberingAsync(id, request, ct)).ToActionResult("Numbering saved.");
}
