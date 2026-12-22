using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Masters;

public partial class VariantService
{
    /// <summary>
    /// Resolves a scanned code: an item barcode, a roll/lot barcode, or an exact SKU.
    /// With a location, the result carries the stock there (for a roll, that roll's remaining length).
    /// </summary>
    public async Task<VariantInfo> LookupAsync(string code, long? locationId, CancellationToken ct)
    {
        code = (code ?? "").Trim();
        var variant = await Infos(db.Set<ItemVariant>().AsNoTracking().Where(v => v.Barcode == code || v.Sku == code.ToUpper()))
            .FirstOrDefaultAsync(ct);
        if (variant is not null)
            return locationId is > 0 ? variant with { Stock = await StockAsync(variant.VariantId, locationId.Value, null, ct) } : variant;

        var lot = await db.Set<Lot>().AsNoTracking().FirstOrDefaultAsync(l => l.Barcode == code, ct)
                  ?? throw new NotFoundException("Barcode", code);
        var info = await GetAsync(lot.VariantId, ct);
        return info with
        {
            LotId = lot.Id, LotNo = lot.LotNo, Shade = lot.Shade,
            Stock = locationId is > 0 ? await StockAsync(lot.VariantId, locationId.Value, lot.Id, ct) : null,
        };
    }

    /// <summary>Search with stock at a location (sum over lots).</summary>
    public async Task<List<VariantInfo>> SearchWithStockAsync(string? term, int take, long locationId, CancellationToken ct)
    {
        var list = await SearchAsync(term, take, ct);
        var ids = list.Select(v => v.VariantId).ToList();
        var stock = await db.Set<StockBalance>().Where(b => b.LocationId == locationId && ids.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { g.Key, Qty = g.Sum(b => b.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return list.Select(v => v with { Stock = stock.GetValueOrDefault(v.VariantId) }).ToList();
    }

    private async Task<decimal> StockAsync(long variantId, long locationId, long? lotId, CancellationToken ct) =>
        await db.Set<StockBalance>().Where(b => b.VariantId == variantId && b.LocationId == locationId && (lotId == null || b.LotId == lotId))
            .SumAsync(b => (decimal?)b.Quantity, ct) ?? 0;
}
