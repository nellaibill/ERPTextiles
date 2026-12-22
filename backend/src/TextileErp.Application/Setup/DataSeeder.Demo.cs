using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TextileErp.Application.Inventory;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public partial class DataSeeder
{
    /// <summary>Posts an opening stock entry for the demo items, including two fabric rolls.</summary>
    private partial async Task SeedDemoStockAsync(CancellationToken ct)
    {
        var stock = services.GetRequiredService<StockPostingService>();
        var lots = services.GetRequiredService<LotService>();
        var series = services.GetRequiredService<NumberSeriesService>();

        var showroom = await db.Set<Location>().OrderBy(l => l.Id).FirstAsync(l => l.Type == LocationType.Showroom, ct);
        var variants = await db.Set<ItemVariant>().Include(v => v.Item).OrderBy(v => v.Id).ToListAsync(ct);
        var date = DateOnly.FromDateTime(DateTime.Today);
        var fy = await years.ForDateAsync(date, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var journal = new StockJournal
        {
            Kind = StockJournalKind.Opening, Date = date, BranchId = showroom.BranchId, FinancialYearId = fy.Id,
            LocationId = showroom.Id, Status = DocStatus.Posted, PostedAt = DateTime.UtcNow, Remarks = "Demo opening stock",
            DocNo = await series.NextAsync("OPN", showroom.BranchId, fy, ct),
        };
        var lineNo = 0;
        foreach (var v in variants)
        {
            if (v.Item!.TrackLots)
            {
                foreach (var (len, shade) in new[] { (50m, "A"), (40m, "B") })
                {
                    var lot = await lots.CreateAsync(v.Id, null, shade, len, date, journal.DocNo, ct);
                    journal.Lines.Add(new StockJournalLine { LineNo = ++lineNo, VariantId = v.Id, LotId = lot.Id, Qty = len, Rate = v.PurchasePrice, Shade = shade });
                }
            }
            else
                journal.Lines.Add(new StockJournalLine { LineNo = ++lineNo, VariantId = v.Id, Qty = v.SalePrice > 5000 ? 3 : 12, Rate = v.PurchasePrice });
        }
        db.Set<StockJournal>().Add(journal);
        await db.SaveChangesAsync(ct);
        await stock.PostAsync("StockOpening", journal.Id, journal.DocNo!, date, journal.BranchId,
            journal.Lines.Select(l => new StockMove(showroom.Id, l.VariantId, l.LotId, l.Qty, l.Rate, l.Id)).ToList(), ct);
        await tx.CommitAsync(ct);
    }
}
