using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Inventory;

/// <summary>One stock change. Positive quantity = into the location, negative = out of it.</summary>
public record StockMove(long LocationId, long VariantId, long? LotId, decimal Qty, decimal Rate, long? LineId = null);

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
                QtyIn = m.Qty > 0 ? m.Qty : 0, QtyOut = m.Qty < 0 ? -m.Qty : 0, Rate = Money.R2(m.Rate),
                DocType = docType, DocId = docId, DocNo = docNo, DocLineId = m.LineId, IsReversal = isReversal, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);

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
        var moves = original.Select(m => new StockMove(m.LocationId, m.VariantId, m.LotId, m.QtyOut - m.QtyIn, m.Rate, m.DocLineId)).ToList();
        await PostAsync(docType, docId, original[0].DocNo, date, original[0].BranchId, moves, ct, isReversal: true);
    }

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
