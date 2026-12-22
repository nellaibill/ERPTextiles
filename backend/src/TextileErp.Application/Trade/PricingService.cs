using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

public class PricingService(IAppDbContext db)
{
    /// <summary>
    /// Default rate for a new line: purchase price for purchases, sale price at the counter,
    /// and for wholesale the customer's price list, else the wholesale price.
    /// </summary>
    public async Task<decimal> RateAsync(DocType type, SalesChannel channel, long? partyId, long variantId, CancellationToken ct)
    {
        var v = await db.Set<ItemVariant>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == variantId, ct)
                ?? throw new NotFoundException("Item", variantId);
        if (DocTypeInfo.Of(type).IsPurchase) return v.PurchasePrice;
        if (channel == SalesChannel.Counter) return v.SalePrice;
        if (partyId is > 0)
        {
            var listPrice = await (from p in db.Set<Party>()
                                   join i in db.Set<PriceListItem>() on p.PriceListId equals i.PriceListId
                                   where p.Id == partyId && i.VariantId == variantId
                                   select (decimal?)i.Price).FirstOrDefaultAsync(ct);
            if (listPrice is { } price) return price;
        }
        return v.WholesalePrice > 0 ? v.WholesalePrice : v.SalePrice;
    }
}
