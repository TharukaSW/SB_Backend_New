using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Dtos.Reports;
using AquaErp.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Application.Services.Reports;

public interface IOperationalReportService
{
    Task<ItemMovementReportDto> GetItemMovementAsync(ItemMovementRequest request, CancellationToken ct = default);
    Task<PoGrnSummaryDto> GetPoGrnSummaryAsync(PoGrnSummaryRequest request, CancellationToken ct = default);
    Task<StockValuationDto> GetStockValuationAsync(DateOnly asAtDate, long? categoryId, CancellationToken ct = default);
}

/// <summary>
/// Item movement, procurement summary and stock valuation.
///
/// All three read the stock ledger rather than recomputing from source documents, so a figure
/// here can always be traced back to the exact document that produced it.
/// </summary>
public sealed class OperationalReportService(IApplicationDbContext db) : IOperationalReportService
{
    public async Task<ItemMovementReportDto> GetItemMovementAsync(
        ItemMovementRequest request, CancellationToken ct = default)
    {
        var fromUtc = request.FromDate.ToDateTime(TimeOnly.MinValue);
        var toUtc = request.ToDate.ToDateTime(TimeOnly.MaxValue);

        var items = db.Items.AsNoTracking().Where(i => i.IsStockItem);

        if (request.ItemId is { } itemId) items = items.Where(i => i.Id == itemId);
        if (request.CategoryId is { } categoryId) items = items.Where(i => i.CategoryId == categoryId);
        if (request.ItemType is { } itemType) items = items.Where(i => (int)i.ItemType == itemType);

        var itemList = await items
            .OrderBy(i => i.ItemCode)
            .Select(i => new
            {
                i.Id, i.ItemCode, i.ItemName,
                CategoryName = i.Category != null ? i.Category.Name : null,
                UnitName = i.Unit.Name
            })
            .ToListAsync(ct);

        var itemIds = itemList.Select(i => i.Id).ToList();

        // Opening comes from the running balance stamped on the last movement before the window,
        // which is one row per item rather than a sum over the whole history.
        var openings = await db.StockLedgers
            .AsNoTracking()
            .Where(l => itemIds.Contains(l.ItemId) && l.MovementDate < fromUtc)
            .GroupBy(l => l.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                LastId = g.Max(x => x.Id)
            })
            .ToListAsync(ct);

        var openingIds = openings.Select(o => o.LastId).ToList();

        var openingBalances = await db.StockLedgers
            .AsNoTracking()
            .Where(l => openingIds.Contains(l.Id))
            .Select(l => new { l.ItemId, l.BalanceQuantity, l.BalanceValue })
            .ToDictionaryAsync(l => l.ItemId, ct);

        var movements = await db.StockLedgers
            .AsNoTracking()
            .Where(l => itemIds.Contains(l.ItemId)
                        && l.MovementDate >= fromUtc
                        && l.MovementDate <= toUtc)
            .GroupBy(l => l.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                InQuantity = g.Sum(x => x.QuantityIn),
                InValue = g.Sum(x => x.ValueIn),
                OutQuantity = g.Sum(x => x.QuantityOut),
                OutValue = g.Sum(x => x.ValueOut)
            })
            .ToDictionaryAsync(x => x.ItemId, ct);

        var details = request.IncludeDetails
            ? (await db.StockLedgers
                .AsNoTracking()
                .Where(l => itemIds.Contains(l.ItemId)
                            && l.MovementDate >= fromUtc
                            && l.MovementDate <= toUtc)
                .OrderBy(l => l.ItemId).ThenBy(l => l.MovementDate).ThenBy(l => l.Id)
                .Select(l => new
                {
                    l.ItemId,
                    Detail = new ItemMovementDetailDto(
                        l.MovementDate, l.MovementType.ToString(), l.SourceDocumentNo,
                        l.QuantityIn, l.QuantityOut, l.UnitCost, l.BalanceQuantity)
                })
                .ToListAsync(ct))
                .GroupBy(x => x.ItemId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Detail).ToList())
            : [];

        var rows = new List<ItemMovementRowDto>();

        foreach (var item in itemList)
        {
            var opening = openingBalances.GetValueOrDefault(item.Id);
            var movement = movements.GetValueOrDefault(item.Id);

            var openingQuantity = opening?.BalanceQuantity ?? 0;
            var openingValue = opening?.BalanceValue ?? 0;
            var inQuantity = movement?.InQuantity ?? 0;
            var inValue = movement?.InValue ?? 0;
            var outQuantity = movement?.OutQuantity ?? 0;
            var outValue = movement?.OutValue ?? 0;

            var closingQuantity = openingQuantity + inQuantity - outQuantity;
            var closingValue = openingValue + inValue - outValue;

            // Items with no opening and no movement add nothing but noise to the report.
            if (openingQuantity == 0 && inQuantity == 0 && outQuantity == 0) continue;

            rows.Add(new ItemMovementRowDto(
                item.Id, item.ItemCode, item.ItemName, item.CategoryName, item.UnitName,
                Round(openingQuantity), Round(openingValue),
                Round(inQuantity), Round(inValue),
                Round(outQuantity), Round(outValue),
                Round(closingQuantity), Round(closingValue),
                closingQuantity > 0 ? Round(closingValue / closingQuantity) : 0,
                details.GetValueOrDefault(item.Id, [])));
        }

        return new ItemMovementReportDto(
            request.FromDate, request.ToDate, rows,
            Round(rows.Sum(r => r.InValue)),
            Round(rows.Sum(r => r.OutValue)),
            Round(rows.Sum(r => r.ClosingValue)));
    }

    public async Task<PoGrnSummaryDto> GetPoGrnSummaryAsync(
        PoGrnSummaryRequest request, CancellationToken ct = default)
    {
        var orders = db.PurchaseOrders
            .AsNoTracking()
            .Where(p => p.PoDate >= request.FromDate
                        && p.PoDate <= request.ToDate
                        && p.Status != DocumentStatus.Cancelled);

        var receipts = db.Grns
            .AsNoTracking()
            .Where(g => g.GrnDate >= request.FromDate
                        && g.GrnDate <= request.ToDate
                        && g.Status != DocumentStatus.Cancelled);

        var returns = db.SupplierReturns
            .AsNoTracking()
            .Where(r => r.ReturnDate >= request.FromDate
                        && r.ReturnDate <= request.ToDate
                        && r.Status != DocumentStatus.Cancelled);

        if (request.SupplierId is { } supplierId)
        {
            orders = orders.Where(p => p.SupplierId == supplierId);
            receipts = receipts.Where(g => g.SupplierId == supplierId);
            returns = returns.Where(r => r.SupplierId == supplierId);
        }

        var orderStats = await orders
            .GroupBy(p => 1)
            .Select(g => new
            {
                Count = g.Count(),
                Value = g.Sum(x => x.NetTotal),
                // Open commitment: ordered value still not received, at order prices.
                Pending = g.Where(x => x.Status == DocumentStatus.Approved
                                       || x.Status == DocumentStatus.PartiallyReceived)
                    .Sum(x => x.Lines.Sum(l => (l.Quantity - l.ReceivedQuantity) * l.UnitPrice))
            })
            .FirstOrDefaultAsync(ct);

        var receiptStats = await receipts
            .GroupBy(g => g.IsDirect)
            .Select(g => new { IsDirect = g.Key, Count = g.Count(), Value = g.Sum(x => x.NetTotal) })
            .ToListAsync(ct);

        var returnStats = await returns
            .GroupBy(r => 1)
            .Select(g => new { Count = g.Count(), Value = g.Sum(x => x.NetTotal) })
            .FirstOrDefaultAsync(ct);

        var regularGrn = receiptStats.FirstOrDefault(r => !r.IsDirect);
        var directGrn = receiptStats.FirstOrDefault(r => r.IsDirect);

        var totals = new PoGrnTotalsDto(
            orderStats?.Count ?? 0,
            Round(orderStats?.Value ?? 0),
            regularGrn?.Count ?? 0,
            Round(regularGrn?.Value ?? 0),
            directGrn?.Count ?? 0,
            Round(directGrn?.Value ?? 0),
            returnStats?.Count ?? 0,
            Round(returnStats?.Value ?? 0),
            Round(orderStats?.Pending ?? 0),
            Round((regularGrn?.Value ?? 0) + (directGrn?.Value ?? 0) - (returnStats?.Value ?? 0)));

        var bySupplier = await BuildSupplierRowsAsync(orders, receipts, returns, ct);

        var documents = request.IncludeDocuments
            ? await BuildDocumentRowsAsync(orders, receipts, returns, ct)
            : [];

        return new PoGrnSummaryDto(request.FromDate, request.ToDate, totals, bySupplier, documents);
    }

    public async Task<StockValuationDto> GetStockValuationAsync(
        DateOnly asAtDate, long? categoryId, CancellationToken ct = default)
    {
        var asAtUtc = asAtDate.ToDateTime(TimeOnly.MaxValue);

        var items = db.Items.AsNoTracking().Where(i => i.IsStockItem);
        if (categoryId is { } id) items = items.Where(i => i.CategoryId == id);

        var itemList = await items
            .Select(i => new
            {
                i.Id, i.ItemCode, i.ItemName,
                CategoryName = i.Category != null ? i.Category.Name : "Uncategorised",
                UnitName = i.Unit.Name
            })
            .ToListAsync(ct);

        var itemIds = itemList.Select(i => i.Id).ToList();

        // Valuation as at a date is the running balance on the last movement up to that date,
        // which is exactly what makes a back dated valuation reproducible.
        var lastMovementIds = await db.StockLedgers
            .AsNoTracking()
            .Where(l => itemIds.Contains(l.ItemId) && l.MovementDate <= asAtUtc)
            .GroupBy(l => l.ItemId)
            .Select(g => g.Max(x => x.Id))
            .ToListAsync(ct);

        var positions = await db.StockLedgers
            .AsNoTracking()
            .Where(l => lastMovementIds.Contains(l.Id))
            .Select(l => new { l.ItemId, l.BalanceQuantity, l.BalanceValue, l.AverageCost })
            .ToDictionaryAsync(l => l.ItemId, ct);

        var rows = itemList
            .Select(item =>
            {
                var position = positions.GetValueOrDefault(item.Id);
                return new
                {
                    item,
                    Quantity = position?.BalanceQuantity ?? 0,
                    Value = position?.BalanceValue ?? 0,
                    AverageCost = position?.AverageCost ?? 0
                };
            })
            .Where(x => x.Quantity != 0)
            .ToList();

        var totalValue = rows.Sum(r => r.Value);

        var valuationRows = rows
            .OrderByDescending(r => r.Value)
            .Select(r => new StockValuationRowDto(
                r.item.Id, r.item.ItemCode, r.item.ItemName, r.item.CategoryName, r.item.UnitName,
                Round(r.Quantity), Round(r.AverageCost), Round(r.Value),
                Percent(r.Value, totalValue)))
            .ToList();

        var byCategory = rows
            .GroupBy(r => r.item.CategoryName)
            .Select(g => new StockValuationCategoryDto(
                g.Key, g.Count(), Round(g.Sum(x => x.Value)), Percent(g.Sum(x => x.Value), totalValue)))
            .OrderByDescending(c => c.Value)
            .ToList();

        return new StockValuationDto(asAtDate, valuationRows, Round(totalValue), byCategory);
    }

    private static async Task<List<PoGrnSupplierRowDto>> BuildSupplierRowsAsync(
        IQueryable<Domain.Entities.Procurement.PurchaseOrder> orders,
        IQueryable<Domain.Entities.Procurement.Grn> receipts,
        IQueryable<Domain.Entities.Procurement.SupplierReturn> returns,
        CancellationToken ct)
    {
        var orderRows = await orders
            .GroupBy(p => new { p.SupplierId, p.Supplier.SupplierCode, p.Supplier.SupplierName })
            .Select(g => new
            {
                g.Key.SupplierId, g.Key.SupplierCode, g.Key.SupplierName,
                Count = g.Count(), Value = g.Sum(x => x.NetTotal)
            })
            .ToListAsync(ct);

        var receiptRows = await receipts
            .GroupBy(g => new { g.SupplierId, g.Supplier.SupplierCode, g.Supplier.SupplierName })
            .Select(g => new
            {
                g.Key.SupplierId, g.Key.SupplierCode, g.Key.SupplierName,
                Count = g.Count(), Value = g.Sum(x => x.NetTotal)
            })
            .ToListAsync(ct);

        var returnRows = await returns
            .GroupBy(r => r.SupplierId)
            .Select(g => new { SupplierId = g.Key, Value = g.Sum(x => x.NetTotal) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.Value, ct);

        // A supplier may appear on orders, receipts or both, so the union covers every case.
        var supplierIds = orderRows.Select(o => o.SupplierId)
            .Union(receiptRows.Select(r => r.SupplierId))
            .ToList();

        return supplierIds
            .Select(supplierId =>
            {
                var order = orderRows.FirstOrDefault(o => o.SupplierId == supplierId);
                var receipt = receiptRows.FirstOrDefault(r => r.SupplierId == supplierId);
                var returnValue = returnRows.GetValueOrDefault(supplierId);

                var orderValue = order?.Value ?? 0;
                var receiptValue = receipt?.Value ?? 0;

                return new PoGrnSupplierRowDto(
                    supplierId,
                    order?.SupplierCode ?? receipt?.SupplierCode ?? string.Empty,
                    order?.SupplierName ?? receipt?.SupplierName ?? string.Empty,
                    order?.Count ?? 0, Round(orderValue),
                    receipt?.Count ?? 0, Round(receiptValue),
                    Round(returnValue),
                    Round(receiptValue - returnValue),
                    Percent(receiptValue, orderValue));
            })
            .OrderByDescending(r => r.NetValue)
            .ToList();
    }

    private static async Task<List<PoGrnDocumentRowDto>> BuildDocumentRowsAsync(
        IQueryable<Domain.Entities.Procurement.PurchaseOrder> orders,
        IQueryable<Domain.Entities.Procurement.Grn> receipts,
        IQueryable<Domain.Entities.Procurement.SupplierReturn> returns,
        CancellationToken ct)
    {
        var orderDocs = await orders
            .Select(p => new PoGrnDocumentRowDto(
                p.IsDirect ? "Direct PO" : "Purchase Order",
                p.Id, p.PoNo, p.PoDate, p.Supplier.SupplierName,
                p.SupplierReferenceNo, p.NetTotal, p.Status.ToString()))
            .ToListAsync(ct);

        var receiptDocs = await receipts
            .Select(g => new PoGrnDocumentRowDto(
                g.IsDirect ? "Direct GRN" : "GRN",
                g.Id, g.GrnNo, g.GrnDate, g.Supplier.SupplierName,
                g.SupplierInvoiceNo, g.NetTotal, g.Status.ToString()))
            .ToListAsync(ct);

        var returnDocs = await returns
            .Select(r => new PoGrnDocumentRowDto(
                "Supplier Return",
                r.Id, r.ReturnNo, r.ReturnDate, r.Supplier.SupplierName,
                r.DebitNoteNo, r.NetTotal, r.Status.ToString()))
            .ToListAsync(ct);

        return orderDocs
            .Concat(receiptDocs)
            .Concat(returnDocs)
            .OrderByDescending(d => d.DocumentDate).ThenBy(d => d.DocumentNo)
            .ToList();
    }

    private static decimal Percent(decimal part, decimal whole)
        => whole == 0 ? 0 : Round(part / whole * 100m);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
