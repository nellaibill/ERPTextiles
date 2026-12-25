using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

/// <summary>
/// How far a new shop has got towards its first bill: shop details, items, stock on the shelves, opening balances,
/// staff logins and the first bill. The dashboard shows it as a checklist until the first bill is made.
/// </summary>
public record GettingStartedDto(bool ShopDetails, int Items, bool StockEntered, int PartiesWithBalance, int Users, bool FirstBill);

public class GettingStartedService(IAppDbContext db)
{
    /// <summary>The name a new installation starts with; a shop still called this has not filled in its details.</summary>
    public const string PlaceholderShopName = "My Textiles";

    public async Task<GettingStartedDto> GetAsync(CancellationToken ct)
    {
        var c = await db.Set<Company>().AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new { x.Name, x.Gstin, x.StateCode, x.Address }).FirstOrDefaultAsync(ct);
        var shopDetails = c is not null && !string.IsNullOrWhiteSpace(c.Name) && c.Name.Trim() != PlaceholderShopName
                          && (!string.IsNullOrWhiteSpace(c.Gstin) || !string.IsNullOrWhiteSpace(c.StateCode))
                          && !string.IsNullOrWhiteSpace(c.Address);

        var items = await db.Set<Item>().CountAsync(i => i.IsActive, ct);
        // Opening stock, or goods bought in: either way there is stock to sell.
        var stock = await db.Set<StockJournal>().AnyAsync(j => j.Kind == StockJournalKind.Opening && j.Status == DocStatus.Posted, ct)
                    || await db.Set<TradeDocument>().AnyAsync(d => (d.Type == DocType.GoodsReceipt || d.Type == DocType.PurchaseInvoice)
                                                                   && d.Status == DocStatus.Posted, ct);
        var parties = await db.Set<Party>().CountAsync(p => p.IsActive && p.OpeningBalance != 0, ct);
        var users = await db.Set<User>().CountAsync(u => u.IsActive, ct);
        // A cancelled bill was still a bill: the shop has started.
        var billed = await db.Set<TradeDocument>().AnyAsync(d => d.Type == DocType.SalesInvoice && d.Status != DocStatus.Draft, ct);
        return new GettingStartedDto(shopDetails, items, stock, parties, users, billed);
    }
}
