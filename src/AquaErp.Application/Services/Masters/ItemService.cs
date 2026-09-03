using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Masters;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Masters;

public interface IItemService
{
    Task<PagedResult<ItemListDto>> GetPagedAsync(ItemQuery query, CancellationToken ct = default);
    Task<ItemDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveItemRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveItemRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<LookupDto>> LookupAsync(string? search, int? itemType, bool? purchasable,
        bool? sellable, bool? productionOnly, CancellationToken ct = default);
    Task<string> NextCodeAsync(int itemType, CancellationToken ct = default);
}

/// <summary>
/// The item master. One table serves raw materials, packaging, finished goods and services;
/// ItemType and the IsProductionItem flag decide where an item shows up rather than a
/// separate master per kind, which keeps one stock ledger and one costing rule for everything.
/// </summary>
public sealed class ItemService(
    IApplicationDbContext db,
    IActivityLogger activity) : IItemService
{
    public async Task<PagedResult<ItemListDto>> GetPagedAsync(ItemQuery query, CancellationToken ct = default)
    {
        var source = db.Items.AsNoTracking();

        if (query.ItemType is { } type) source = source.Where(i => (int)i.ItemType == type);
        if (query.CategoryId is { } categoryId) source = source.Where(i => i.CategoryId == categoryId);
        if (query.IsProductionItem is { } production) source = source.Where(i => i.IsProductionItem == production);
        if (query.IsSellable is { } sellable) source = source.Where(i => i.IsSellable == sellable);
        if (query.IsPurchasable is { } purchasable) source = source.Where(i => i.IsPurchasable == purchasable);
        if (query.IsActive is { } active) source = source.Where(i => i.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(i =>
                i.ItemCode.Contains(term) ||
                i.ItemName.Contains(term) ||
                (i.Barcode != null && i.Barcode.Contains(term)));
        }

        // Left join the balance so items that have never moved still appear, showing zero.
        var joined = from item in source
                     join balance in db.StockBalances.AsNoTracking()
                         on item.Id equals balance.ItemId into balances
                     from balance in balances.DefaultIfEmpty()
                     select new { item, balance };

        if (query.BelowReorderLevel == true)
        {
            joined = joined.Where(x => x.item.ReorderLevel > 0
                                       && (x.balance == null || x.balance.QuantityOnHand <= x.item.ReorderLevel));
        }

        var total = await joined.CountAsync(ct);

        var rows = await joined
            .OrderBy(x => x.item.ItemCode)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(x => new ItemListDto(
                x.item.Id, x.item.ItemCode, x.item.ItemName,
                (int)x.item.ItemType, x.item.ItemType.ToString(),
                x.item.Category != null ? x.item.Category.Name : null,
                x.item.Unit.Name,
                x.item.IsProductionItem, x.item.IsSellable, x.item.IsPurchasable, x.item.IsStockItem,
                x.item.ReorderLevel, x.item.StandardCost, x.item.SellingPrice,
                x.balance != null ? x.balance.QuantityOnHand : 0,
                x.balance != null ? x.balance.AverageCost : 0,
                x.item.IsActive))
            .ToListAsync(ct);

        return PagedResult<ItemListDto>.Create(rows, query.Page, query.PageSize, total);
    }

    public async Task<ItemDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
        => await (from item in db.Items.AsNoTracking().Where(i => i.Id == id)
                  join balance in db.StockBalances.AsNoTracking()
                      on item.Id equals balance.ItemId into balances
                  from balance in balances.DefaultIfEmpty()
                  select new ItemDetailDto(
                      item.Id, item.ItemCode, item.ItemName, item.Description,
                      (int)item.ItemType, item.IsProductionItem, item.IsSellable,
                      item.IsPurchasable, item.IsStockItem,
                      item.CategoryId, item.Category != null ? item.Category.Name : null,
                      item.UnitId, item.Unit.Name,
                      item.TaxCodeId, item.TaxCode != null ? item.TaxCode.Name : null,
                      item.ReorderLevel, item.StandardCost, item.SellingPrice,
                      item.VolumeLitres, item.IsReturnableContainer, item.Barcode, item.IsActive,
                      balance != null ? balance.QuantityOnHand : 0,
                      balance != null ? balance.AverageCost : 0,
                      balance != null ? balance.TotalValue : 0))
            .FirstOrDefaultAsync(ct);

    public async Task<Result<long>> CreateAsync(SaveItemRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        var item = new Item();
        Apply(item, request);

        db.Items.Add(item);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("ITEM_CREATED", nameof(Item), item.Id, item.ItemCode, ct: ct);
        return Result<long>.Success(item.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveItemRequest request, CancellationToken ct = default)
    {
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return Result.Fail("NOT_FOUND", "Item not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        // Changing the unit after stock has moved would silently reinterpret every historic
        // quantity, so it is blocked once there is history.
        if (item.UnitId != request.UnitId
            && await db.StockLedgers.AnyAsync(l => l.ItemId == id, ct))
        {
            return Result.Fail("UNIT_LOCKED",
                "The unit of measure cannot be changed once the item has stock movements.");
        }

        Apply(item, request);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("ITEM_UPDATED", nameof(Item), item.Id, item.ItemCode, ct: ct);
        return Result.Success();
    }

    /// <summary>
    /// Soft deletes an item, but only when nothing references it. Deactivating is the normal
    /// way to retire an item that has history.
    /// </summary>
    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return Result.Fail("NOT_FOUND", "Item not found.");

        if (await db.StockLedgers.AnyAsync(l => l.ItemId == id, ct))
        {
            return Result.Fail("IN_USE",
                "This item has stock movements and cannot be deleted. Mark it inactive instead.");
        }

        var referenced =
            await db.PurchaseOrderLines.AnyAsync(l => l.ItemId == id, ct) ||
            await db.GrnLines.AnyAsync(l => l.ItemId == id, ct) ||
            await db.SalesOrderLines.AnyAsync(l => l.ItemId == id, ct) ||
            await db.BillOfMaterialLines.AnyAsync(l => l.ComponentItemId == id, ct);

        if (referenced)
        {
            return Result.Fail("IN_USE",
                "This item is used on existing documents and cannot be deleted. Mark it inactive instead.");
        }

        db.Items.Remove(item);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("ITEM_DELETED", nameof(Item), item.Id, item.ItemCode, ct: ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupDto>> LookupAsync(
        string? search, int? itemType, bool? purchasable, bool? sellable, bool? productionOnly,
        CancellationToken ct = default)
    {
        var source = db.Items.AsNoTracking().Where(i => i.IsActive);

        if (itemType is { } type) source = source.Where(i => (int)i.ItemType == type);
        if (purchasable == true) source = source.Where(i => i.IsPurchasable);
        if (sellable == true) source = source.Where(i => i.IsSellable);
        if (productionOnly == true) source = source.Where(i => i.IsProductionItem);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            source = source.Where(i => i.ItemCode.Contains(term) || i.ItemName.Contains(term));
        }

        return await source
            .OrderBy(i => i.ItemName)
            .Take(50)
            .Select(i => new LookupDto(i.Id, i.ItemCode, i.ItemName))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Suggests the next code for a type, so codes stay tidy without forcing anyone to look up
    /// what was used last. The user can still overwrite it.
    /// </summary>
    public async Task<string> NextCodeAsync(int itemType, CancellationToken ct = default)
    {
        var prefix = ((ItemType)itemType) switch
        {
            ItemType.RawMaterial => "RM",
            ItemType.Packaging => "PK",
            ItemType.FinishedGood => "FG",
            ItemType.Consumable => "CN",
            ItemType.Service => "SV",
            ItemType.Asset => "AS",
            _ => "IT"
        };

        var lastNumber = await db.Items
            .IgnoreQueryFilters()
            .Where(i => i.ItemCode.StartsWith(prefix))
            .Select(i => i.ItemCode)
            .ToListAsync(ct);

        var highest = lastNumber
            .Select(code => int.TryParse(code[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{(highest + 1).ToString().PadLeft(5, '0')}";
    }

    private async Task<Result> ValidateAsync(SaveItemRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.ItemCode)) errors.Add("An item code is required.");
        if (string.IsNullOrWhiteSpace(request.ItemName)) errors.Add("An item name is required.");
        if (request.StandardCost < 0) errors.Add("The standard cost cannot be negative.");
        if (request.SellingPrice < 0) errors.Add("The selling price cannot be negative.");

        if (!Enum.IsDefined((ItemType)request.ItemType)) errors.Add("The item type is not recognised.");

        if (await db.Items.IgnoreQueryFilters()
                .AnyAsync(i => i.ItemCode == request.ItemCode && i.Id != existingId && !i.IsDeleted, ct))
        {
            errors.Add($"Item code {request.ItemCode} is already in use.");
        }

        if (!await db.Units.AnyAsync(u => u.Id == request.UnitId && u.IsActive, ct))
            errors.Add("The selected unit of measure does not exist or is inactive.");

        if (request.CategoryId is { } categoryId
            && !await db.ItemCategories.AnyAsync(c => c.Id == categoryId, ct))
        {
            errors.Add("The selected category does not exist.");
        }

        // A production item has to be something production can actually handle.
        if (request.IsProductionItem
            && (ItemType)request.ItemType is ItemType.Service or ItemType.Asset)
        {
            errors.Add("A service or asset cannot be marked as a production item.");
        }

        if (!request.IsStockItem && (ItemType)request.ItemType != ItemType.Service)
        {
            errors.Add("Only a service may be marked as a non stock item.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The item could not be saved.", errors);
    }

    private static void Apply(Item item, SaveItemRequest request)
    {
        item.ItemCode = request.ItemCode.Trim();
        item.ItemName = request.ItemName.Trim();
        item.Description = request.Description;
        item.ItemType = (ItemType)request.ItemType;
        item.IsProductionItem = request.IsProductionItem;
        item.IsSellable = request.IsSellable;
        item.IsPurchasable = request.IsPurchasable;
        item.IsStockItem = request.IsStockItem;
        item.CategoryId = request.CategoryId;
        item.UnitId = request.UnitId;
        item.TaxCodeId = request.TaxCodeId;
        item.ReorderLevel = request.ReorderLevel;
        item.StandardCost = request.StandardCost;
        item.SellingPrice = request.SellingPrice;
        item.VolumeLitres = request.VolumeLitres;
        item.IsReturnableContainer = request.IsReturnableContainer;
        item.Barcode = string.IsNullOrWhiteSpace(request.Barcode) ? null : request.Barcode.Trim();
        item.IsActive = request.IsActive;
    }
}
