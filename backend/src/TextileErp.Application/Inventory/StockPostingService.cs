using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Inventory;

/// <summary>
/// One stock change. Positive quantity = into the location, negative = out of it. <paramref name="SetsCost"/>: the move
/// changes the item's average cost at its own rate (goods from or back to a supplier, opening stock). Other moves go at
/// the average cost and leave it as it is.
/// </summary>
public record StockMove(long LocationId, long VariantId, long? LotId, decimal Qty, decimal Rate, long? LineId = null, bool SetsCost = false);

/// <summary>Stock rows that are not a document of their own.</summary>
public static class StockMoveTypes
{
    /// <summary>
    /// A purchase invoice's cost carried over goods its receipt already brought in: a matched out and in of the same
    /// goods, at the receipt's cost and at the invoice's. They change the stock value and the average cost, never the
    /// quantity, so item ledgers and stock ageing leave them out.
    /// </summary>
    public const string PurchaseCost = "PurchaseCost";
}

/// <summary>
/// The single place stock changes. Callers run it inside their own transaction together with the document,
/// so either everything is saved or nothing is.
/// </summary>
public class StockPostingService(IAppDbContext db, CompanyService company)
{
    public async Task PostAsync(string docType, long docId, string docNo, DateOnly date, long branchId,
        IReadOnlyList<StockMove> moves, CancellationToken ct, bool isReversal = false)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Stock must be posted inside a transaction.");

        var now = DateTime.UtcNow;
        foreach (var m in moves.Where(m => m.Qty != 0))
        {
            db.Set<StockMovement>().Add(new StockMovement
            {
                Date = date, BranchId = branchId, LocationId = m.LocationId, VariantId = m.VariantId, LotId = m.LotId,
                QtyIn = m.Qty > 0 ? m.Qty : 0, QtyOut = m.Qty < 0 ? -m.Qty : 0, Rate = Math.Round(m.Rate, 4),
                DocType = docType, DocId = docId, DocNo = docNo, DocLineId = m.LineId, IsReversal = isReversal,
                SetsCost = m.SetsCost, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);

        // Average cost first, from the stock held before these moves.
        foreach (var g in moves.Where(m => m.SetsCost && m.Qty != 0).GroupBy(m => m.VariantId))
            await UpdateAverageCostAsync(g.Key, g.Sum(m => m.Qty), g.Sum(m => m.Qty * Math.Round(m.Rate, 4)), ct);

        var settings = await company.SettingsAsync(ct);
        var shortages = new List<(long Variant, long Location, long? Lot, decimal Left)>();

        // Atomic upsert per (location, variant, lot): safe when several counters bill the same item at once.
        foreach (var g in moves.GroupBy(m => (m.LocationId, m.VariantId, m.LotId)))
        {
            var delta = g.Sum(m => m.Qty);
            if (delta == 0) continue;
            var qty = (await db.QueryAsync(
                """
                INSERT INTO stock_balances (location_id, variant_id, lot_id, quantity) VALUES ($1, $2, $3, $4)
                ON CONFLICT (location_id, variant_id, lot_id) DO UPDATE SET quantity = stock_balances.quantity + EXCLUDED.quantity
                RETURNING quantity
                """, r => r.GetDecimal(0), ct, g.Key.LocationId, g.Key.VariantId, g.Key.LotId, delta))[0];

            // Lots cannot go negative at all (a roll has a physical length); plain items follow the company setting.
            if (delta < 0 && qty < 0 && (g.Key.LotId is not null || !settings.AllowNegativeStock))
                shortages.Add((g.Key.VariantId, g.Key.LocationId, g.Key.LotId, qty - delta));
        }

        if (shortages.Count > 0) throw new DomainException(await DescribeShortagesAsync(shortages, ct));
    }

    /// <summary>Adds reversing rows for everything a document posted (used when a document is cancelled).</summary>
    public async Task ReverseAsync(string docType, long docId, DateOnly date, CancellationToken ct)
    {
        var original = await db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.DocType == docType && m.DocId == docId && !m.IsReversal).ToListAsync(ct);
        if (original.Count == 0) return;
        var moves = original.Select(m => new StockMove(m.LocationId, m.VariantId, m.LotId, m.QtyOut - m.QtyIn, m.Rate, m.DocLineId, m.SetsCost)).ToList();
        await PostAsync(docType, docId, original[0].DocNo, date, original[0].BranchId, moves, ct, isReversal: true);
    }

    /// <summary>
    /// Moving weighted average: (stock held x average + value of this entry) / (stock held + quantity).
    /// Goods coming in when nothing is held (or stock is negative) set the average to their own rate.
    /// Goods going back to a supplier take their value out; if that would leave nothing, or a negative value,
    /// the average stays as it was. Before the first such entry the purchase price stands in for the average.
    /// The row lock on the item serialises two purchases of the same item posted at once.
    /// </summary>
    private Task<int> UpdateAverageCostAsync(long variantId, decimal qty, decimal value, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            UPDATE item_variants v SET avg_cost = CASE
                WHEN h.qty > 0 AND h.qty + $2 > 0 AND h.qty * h.cost + $3 >= 0 THEN ROUND((h.qty * h.cost + $3) / (h.qty + $2), 4)
                WHEN h.qty <= 0 AND $2 > 0 THEN ROUND($3 / $2, 4)
                ELSE h.cost END
            FROM (SELECT COALESCE(SUM(b.quantity), 0) AS qty, COALESCE(NULLIF(x.avg_cost, 0), x.purchase_price) AS cost
                  FROM item_variants x LEFT JOIN stock_balances b ON b.variant_id = x.id WHERE x.id = $1
                  GROUP BY x.avg_cost, x.purchase_price) h
            WHERE v.id = $1
            """, ct, variantId, qty, value);

    private async Task<string> DescribeShortagesAsync(List<(long Variant, long Location, long? Lot, decimal Left)> list, CancellationToken ct)
    {
        var ids = list.Select(s => s.Variant).ToList();
        var names = await db.Set<ItemVariant>().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, Name = v.Item!.Name + (v.Size != null ? " - " + v.Size : "") + (v.Color != null ? " - " + v.Color : "") })
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var lines = list.Select(s => $"{names.GetValueOrDefault(s.Variant)}{(s.Lot is null ? "" : " (roll/lot)")}: only {Math.Max(0, s.Left):0.###} available");
        return "Not enough stock. " + string.Join("; ", lines) + ".";
    }
}

public class LotService(IAppDbContext db)
{
    /// <summary>Creates a roll / lot with its own barcode. Lot number defaults to the barcode.</summary>
    public async Task<Lot> CreateAsync(long variantId, string? lotNo, string? shade, decimal qty, DateOnly date, string? sourceDocNo, CancellationToken ct)
    {
        var barcode = await ItemService.NextBarcodeAsync(db, ct);
        var lot = new Lot
        {
            VariantId = variantId, LotNo = string.IsNullOrWhiteSpace(lotNo) ? barcode : lotNo.Trim(), Shade = shade?.Trim(),
            Barcode = barcode, InitialQty = qty, ReceivedOn = date, SourceDocNo = sourceDocNo,
        };
        db.Set<Lot>().Add(lot);
        await db.SaveChangesAsync(ct);
        return lot;
    }
}
