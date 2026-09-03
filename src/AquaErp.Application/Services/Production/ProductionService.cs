using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Production;
using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Production;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Production;

public interface IBomService
{
    Task<IReadOnlyList<BomListDto>> GetAllAsync(long? itemId, CancellationToken ct = default);
    Task<BomDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveBomRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveBomRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    /// <summary>Works out what a target output needs, and whether the stock is there.</summary>
    Task<Result<BomExplosionDto>> ExplodeAsync(long itemId, decimal targetQuantity, CancellationToken ct = default);
}

public interface IProductionService
{
    Task<PagedResult<ProductionOrderListDto>> GetPagedAsync(ProductionOrderQuery query, CancellationToken ct = default);
    Task<ProductionOrderDetailDto?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Result<long>> CreateAsync(SaveProductionOrderRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(long id, SaveProductionOrderRequest request, CancellationToken ct = default);
    Task<Result> DeleteAsync(long id, CancellationToken ct = default);
    Task<Result> SubmitAsync(long id, CancellationToken ct = default);
    Task<Result> ApproveAsync(long id, string? remarks, CancellationToken ct = default);
    Task<Result> RejectAsync(long id, string remarks, CancellationToken ct = default);
    Task<Result> CancelAsync(long id, string reason, CancellationToken ct = default);
}

/// <summary>
/// Recipes. Versioning them means an old production run can still be explained after the recipe
/// changes, and only one version per item may be active so a run never has to guess.
/// </summary>
public sealed class BomService(
    IApplicationDbContext db,
    IActivityLogger activity) : IBomService
{
    public async Task<IReadOnlyList<BomListDto>> GetAllAsync(long? itemId, CancellationToken ct = default)
    {
        var source = db.BillOfMaterials.AsNoTracking();
        if (itemId is { } id) source = source.Where(b => b.ItemId == id);

        return await source
            .OrderBy(b => b.Item.ItemCode).ThenBy(b => b.Version)
            .Select(b => new BomListDto(
                b.Id, b.ItemId, b.Item.ItemCode, b.Item.ItemName, b.Version, b.BatchQuantity,
                b.Lines.Count,
                // Priced at today's average, so the figure moves with the market rather than
                // being frozen at whatever it was when the recipe was written.
                b.Lines.Sum(l =>
                    l.Quantity * (1 + l.WastagePercent / 100m) *
                    (db.StockBalances.Where(s => s.ItemId == l.ComponentItemId)
                         .Select(s => (decimal?)s.AverageCost).FirstOrDefault()
                     ?? l.ComponentItem.StandardCost)),
                b.IsActive))
            .ToListAsync(ct);
    }

    public async Task<BomDetailDto?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var bom = await db.BillOfMaterials
            .AsNoTracking()
            .Where(b => b.Id == id)
            .Select(b => new
            {
                b.Id, b.ItemId, b.Item.ItemCode, b.Item.ItemName,
                UnitName = b.Item.Unit.Name,
                b.Version, b.BatchQuantity, b.Remarks, b.IsActive,
                Lines = b.Lines.OrderBy(l => l.LineNo).Select(l => new
                {
                    l.Id, l.LineNo, l.ComponentItemId,
                    ComponentCode = l.ComponentItem.ItemCode,
                    ComponentName = l.ComponentItem.ItemName,
                    UnitName = l.ComponentItem.Unit.Name,
                    l.Quantity, l.WastagePercent, l.Remarks,
                    StandardCost = l.ComponentItem.StandardCost
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (bom is null) return null;

        var componentIds = bom.Lines.Select(l => l.ComponentItemId).ToList();
        var balances = await db.StockBalances
            .Where(s => componentIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => new { s.AverageCost, s.QuantityOnHand, s.ReservedQuantity }, ct);

        var lines = bom.Lines.Select(l =>
        {
            var balance = balances.GetValueOrDefault(l.ComponentItemId);
            var cost = balance?.AverageCost is > 0 ? balance.AverageCost : l.StandardCost;
            var effective = Round(l.Quantity * (1 + l.WastagePercent / 100m));

            return new BomLineDto(
                l.Id, l.LineNo, l.ComponentItemId, l.ComponentCode, l.ComponentName, l.UnitName,
                l.Quantity, l.WastagePercent, effective, cost, Round(effective * cost),
                balance is null ? 0 : balance.QuantityOnHand - balance.ReservedQuantity,
                l.Remarks);
        }).ToList();

        return new BomDetailDto(
            bom.Id, bom.ItemId, bom.ItemCode, bom.ItemName, bom.UnitName,
            bom.Version, bom.BatchQuantity, bom.Remarks, bom.IsActive,
            Round(lines.Sum(l => l.LineCost)), lines);
    }

    public async Task<Result<long>> CreateAsync(SaveBomRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.IsFailure)
            return Result<long>.Fail(validation.ErrorCode!, validation.ErrorMessage!, validation.Details);

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (request.IsActive) await DeactivateOtherVersionsAsync(request.ItemId, null, ct);

        var bom = new BillOfMaterial
        {
            ItemId = request.ItemId,
            Version = request.Version.Trim(),
            BatchQuantity = request.BatchQuantity,
            Remarks = request.Remarks,
            IsActive = request.IsActive
        };

        BuildLines(bom, request);

        db.BillOfMaterials.Add(bom);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("BOM_CREATED", nameof(BillOfMaterial), bom.Id, bom.Version, ct: ct);
        return Result<long>.Success(bom.Id);
    }

    public async Task<Result> UpdateAsync(long id, SaveBomRequest request, CancellationToken ct = default)
    {
        var bom = await db.BillOfMaterials.Include(b => b.Lines).FirstOrDefaultAsync(b => b.Id == id, ct);
        if (bom is null) return Result.Fail("NOT_FOUND", "Bill of material not found.");

        var validation = await ValidateAsync(request, id, ct);
        if (validation.IsFailure) return validation;

        await using var transaction = await db.BeginTransactionAsync(ct);

        if (request.IsActive) await DeactivateOtherVersionsAsync(request.ItemId, id, ct);

        bom.Version = request.Version.Trim();
        bom.BatchQuantity = request.BatchQuantity;
        bom.Remarks = request.Remarks;
        bom.IsActive = request.IsActive;

        db.BillOfMaterialLines.RemoveRange(bom.Lines);
        bom.Lines.Clear();
        BuildLines(bom, request);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await activity.LogAsync("BOM_UPDATED", nameof(BillOfMaterial), bom.Id, bom.Version, ct: ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long id, CancellationToken ct = default)
    {
        var bom = await db.BillOfMaterials.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (bom is null) return Result.Fail("NOT_FOUND", "Bill of material not found.");

        if (await db.ProductionOrders.AnyAsync(p => p.BillOfMaterialId == id, ct))
        {
            return Result.Fail("IN_USE",
                "Production runs reference this recipe and it cannot be deleted. Mark it inactive instead.");
        }

        db.BillOfMaterials.Remove(bom);
        await db.SaveChangesAsync(ct);

        await activity.LogAsync("BOM_DELETED", nameof(BillOfMaterial), id, bom.Version, ct: ct);
        return Result.Success();
    }

    public async Task<Result<BomExplosionDto>> ExplodeAsync(
        long itemId, decimal targetQuantity, CancellationToken ct = default)
    {
        if (targetQuantity <= 0)
        {
            return Result<BomExplosionDto>.Fail("INVALID_QUANTITY", "The target quantity must be above zero.");
        }

        var bom = await db.BillOfMaterials
            .AsNoTracking()
            .Where(b => b.ItemId == itemId && b.IsActive)
            .Select(b => new
            {
                b.Id, b.BatchQuantity, ItemName = b.Item.ItemName,
                Lines = b.Lines.Select(l => new
                {
                    l.ComponentItemId,
                    Code = l.ComponentItem.ItemCode,
                    Name = l.ComponentItem.ItemName,
                    UnitName = l.ComponentItem.Unit.Name,
                    l.Quantity, l.WastagePercent,
                    StandardCost = l.ComponentItem.StandardCost
                }).ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (bom is null)
        {
            return Result<BomExplosionDto>.Fail("NO_ACTIVE_BOM",
                "This item has no active bill of material. Create one before planning a run.");
        }

        if (bom.BatchQuantity <= 0)
        {
            return Result<BomExplosionDto>.Fail("INVALID_BOM",
                "The bill of material has a batch quantity of zero and cannot be scaled.");
        }

        var componentIds = bom.Lines.Select(l => l.ComponentItemId).ToList();
        var balances = await db.StockBalances
            .Where(s => componentIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => new { s.AverageCost, s.QuantityOnHand, s.ReservedQuantity }, ct);

        // Scale the recipe from its batch size up to the requested output.
        var factor = targetQuantity / bom.BatchQuantity;

        var components = bom.Lines.Select(l =>
        {
            var balance = balances.GetValueOrDefault(l.ComponentItemId);
            var cost = balance?.AverageCost is > 0 ? balance.AverageCost : l.StandardCost;
            var required = Round(l.Quantity * (1 + l.WastagePercent / 100m) * factor);
            var available = balance is null ? 0 : balance.QuantityOnHand - balance.ReservedQuantity;

            return new BomExplosionLineDto(
                l.ComponentItemId, l.Code, l.Name, l.UnitName,
                required, available, Math.Max(0, required - available),
                cost, Round(required * cost));
        }).ToList();

        return Result<BomExplosionDto>.Success(new BomExplosionDto(
            itemId, bom.ItemName, targetQuantity,
            Round(components.Sum(c => c.LineCost)),
            components.Any(c => c.ShortfallQuantity > 0),
            components));
    }

    /// <summary>Only one version per item may be active, so a run never has to choose between two.</summary>
    private async Task DeactivateOtherVersionsAsync(long itemId, long? exceptId, CancellationToken ct)
    {
        var others = await db.BillOfMaterials
            .Where(b => b.ItemId == itemId && b.IsActive && b.Id != exceptId)
            .ToListAsync(ct);

        foreach (var other in others) other.IsActive = false;
    }

    private async Task<Result> ValidateAsync(SaveBomRequest request, long? existingId, CancellationToken ct)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Version)) errors.Add("A version is required.");
        if (request.BatchQuantity <= 0) errors.Add("The batch quantity must be above zero.");
        if (request.Lines.Count == 0) errors.Add("A bill of material needs at least one component.");
        if (request.Lines.Any(l => l.Quantity <= 0)) errors.Add("Every component needs a quantity above zero.");
        if (request.Lines.Any(l => l.WastagePercent is < 0 or > 100))
            errors.Add("Wastage must be between 0 and 100 percent.");

        // A recipe that consumes its own output would loop forever when exploded.
        if (request.Lines.Any(l => l.ComponentItemId == request.ItemId))
        {
            errors.Add("A product cannot be a component of its own bill of material.");
        }

        var componentIds = request.Lines.Select(l => l.ComponentItemId).ToList();
        if (componentIds.Count != componentIds.Distinct().Count())
        {
            errors.Add("The same component appears more than once.");
        }

        var product = await db.Items
            .Where(i => i.Id == request.ItemId)
            .Select(i => new { i.IsProductionItem, i.IsActive })
            .FirstOrDefaultAsync(ct);

        if (product is null) errors.Add("The selected product does not exist.");
        else if (!product.IsProductionItem)
            errors.Add("The selected product is not marked as a production item.");

        var validComponents = await db.Items
            .Where(i => componentIds.Contains(i.Id) && i.IsActive && i.IsStockItem)
            .Select(i => i.Id).ToListAsync(ct);

        foreach (var missing in componentIds.Except(validComponents))
        {
            errors.Add($"Component {missing} does not exist, is inactive, or is not a stock item.");
        }

        if (await db.BillOfMaterials.AnyAsync(
                b => b.ItemId == request.ItemId && b.Version == request.Version && b.Id != existingId, ct))
        {
            errors.Add($"Version {request.Version} already exists for this product.");
        }

        return errors.Count == 0
            ? Result.Success()
            : Result.Fail("VALIDATION_FAILED", "The bill of material could not be saved.", errors);
    }

    private static void BuildLines(BillOfMaterial bom, SaveBomRequest request)
    {
        var lineNo = 1;

        foreach (var line in request.Lines)
        {
            bom.Lines.Add(new BillOfMaterialLine
            {
                LineNo = lineNo++,
                ComponentItemId = line.ComponentItemId,
                Quantity = line.Quantity,
                WastagePercent = line.WastagePercent,
                Remarks = line.Remarks
            });
        }
    }

    private static decimal Round(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
