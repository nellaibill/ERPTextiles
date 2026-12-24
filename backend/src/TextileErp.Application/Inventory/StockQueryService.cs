using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Common;
using TextileErp.Domain;

namespace TextileErp.Application.Inventory;

public record StockRow(long VariantId, string ItemCode, string Name, string Sku, string Barcode, string Category, string Uom,
    long LocationId, string Location, long? LotId, string? LotNo, string? Shade, string? LotBarcode,
    decimal Quantity, decimal Cost, decimal Value, decimal SalePrice, decimal ReorderLevel);

public record StockLedgerRow(DateOnly Date, string DocType, string DocNo, long DocId, string Location, string? LotNo,
    decimal QtyIn, decimal QtyOut, decimal Balance, decimal Rate, bool IsReversal);

public record LotStock(long LotId, string LotNo, string? Shade, string Barcode, decimal Quantity, DateOnly ReceivedOn);

public class StockQueryService(IAppDbContext db, ICurrentUser user)
{
    public async Task<PagedResult<StockRow>> BalancesAsync(long? locationId, string? search, long? categoryId, bool inStockOnly,
        bool belowReorder, int page, int pageSize, CancellationToken ct)
    {
        var q = from b in db.Set<StockBalance>().AsNoTracking()
                join v in db.Set<ItemVariant>() on b.VariantId equals v.Id
                join l in db.Set<Location>() on b.LocationId equals l.Id
                join lot in db.Set<Lot>() on b.LotId equals lot.Id into lots
                from lot in lots.DefaultIfEmpty()
                where l.BranchId == user.BranchId
                select new { b, v, l, lot };

        if (locationId is > 0) q = q.Where(x => x.b.LocationId == locationId);
        if (categoryId is > 0) q = q.Where(x => x.v.Item!.CategoryId == categoryId);
        if (inStockOnly) q = q.Where(x => x.b.Quantity != 0);
        if (belowReorder) q = q.Where(x => x.b.Quantity <= x.v.Item!.ReorderLevel && x.v.Item.ReorderLevel > 0);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = search.Trim();
            q = q.Where(x => x.v.Barcode == t || (x.lot != null && (x.lot.Barcode == t || x.lot.LotNo == t))
                             || EF.Functions.ILike(x.v.Sku, $"{t}%") || EF.Functions.ILike(x.v.Item!.Name, $"%{t}%"));
        }

        var total = await q.CountAsync(ct);
        var size = Math.Clamp(pageSize, 1, 500);
        var items = await q.OrderBy(x => x.v.Item!.Name).ThenBy(x => x.v.Id).ThenBy(x => x.l.Id).ThenBy(x => x.b.LotId)
            .Skip((Math.Max(1, page) - 1) * size).Take(size)
            .Select(x => new StockRow(x.v.Id, x.v.Item!.Code,
                x.v.Item.Name + (x.v.Size != null ? " - " + x.v.Size : "") + (x.v.Color != null ? " - " + x.v.Color : ""),
                x.v.Sku, x.v.Barcode, x.v.Item.Category!.Name, x.v.Item.Uom!.Code, x.l.Id, x.l.Name,
                x.b.LotId, x.lot != null ? x.lot.LotNo : null, x.lot != null ? x.lot.Shade : null, x.lot != null ? x.lot.Barcode : null,
                x.b.Quantity, x.v.AvgCost > 0 ? x.v.AvgCost : x.v.PurchasePrice,
                x.b.Quantity * (x.v.AvgCost > 0 ? x.v.AvgCost : x.v.PurchasePrice), x.v.SalePrice, x.v.Item.ReorderLevel))
            .ToListAsync(ct);
        return new PagedResult<StockRow>(items, total, page, size);
    }

    public async Task<List<StockLedgerRow>> LedgerAsync(long variantId, long? locationId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var q = db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.VariantId == variantId && m.BranchId == user.BranchId && m.DocType != StockMoveTypes.PurchaseCost);
        if (locationId is > 0) q = q.Where(m => m.LocationId == locationId);

        var opening = await q.Where(m => m.Date < fromDate).SumAsync(m => (decimal?)(m.QtyIn - m.QtyOut), ct) ?? 0;
        var rows = await (from m in q.Where(m => m.Date >= fromDate && m.Date <= toDate)
                          join l in db.Set<Location>() on m.LocationId equals l.Id
                          join lot in db.Set<Lot>() on m.LotId equals lot.Id into lots
                          from lot in lots.DefaultIfEmpty()
                          orderby m.Date, m.Id
                          select new { m, Location = l.Name, LotNo = lot != null ? lot.LotNo : null }).ToListAsync(ct);

        var result = new List<StockLedgerRow> { new(fromDate, "Opening", "", 0, "", null, 0, 0, opening, 0, false) };
        var balance = opening;
        foreach (var r in rows)
        {
            balance += r.m.QtyIn - r.m.QtyOut;
            result.Add(new StockLedgerRow(r.m.Date, r.m.DocType, r.m.DocNo, r.m.DocId, r.Location, r.LotNo, r.m.QtyIn, r.m.QtyOut, balance, r.m.Rate, r.m.IsReversal));
        }
        return result;
    }

    /// <summary>Rolls / lots of a variant that still have stock at a location.</summary>
    public Task<List<LotStock>> LotsAsync(long variantId, long locationId, CancellationToken ct) =>
        (from b in db.Set<StockBalance>().AsNoTracking()
         join lot in db.Set<Lot>() on b.LotId equals lot.Id
         where b.VariantId == variantId && b.LocationId == locationId && b.Quantity > 0
         orderby lot.ReceivedOn, lot.Id
         select new LotStock(lot.Id, lot.LotNo, lot.Shade, lot.Barcode, b.Quantity, lot.ReceivedOn)).ToListAsync(ct);

    public async Task<decimal> AvailableAsync(long variantId, long locationId, long? lotId, CancellationToken ct) =>
        await db.Set<StockBalance>().Where(b => b.VariantId == variantId && b.LocationId == locationId && (lotId == null || b.LotId == lotId))
            .SumAsync(b => (decimal?)b.Quantity, ct) ?? 0;
}

