using System.Text.Json;
using TextileErp.Application.Pos;
using TextileErp.Application.Trade;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Bills to customers may not carry a ₹0 line (decided 22 Dec 2026). Purchases may: free goods.</summary>
[Collection("api")]
public class ZeroPriceTests(ApiFixture api)
{
    private const string Apparel = "Apparel & made-ups (value based)";

    private static string Title(string problem) => JsonDocument.Parse(problem).RootElement.GetProperty("title").GetString()!;

    /// <summary>A priced item and an unpriced one, five of each in the showroom. The unpriced one is bought free.</summary>
    private async Task<(long Shop, long Priced, long Unpriced)> SetUpStockAsync()
    {
        var shop = await api.ShowroomAsync();
        var priced = (await api.CreateItemAsync(Apparel, purchase: 300, sale: 600)).Variants[0].Id;
        var unpriced = (await api.CreateItemAsync(Apparel, purchase: 0, sale: 0)).Variants[0].Id;
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var bought = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(priced, 5, 300), Line(unpriced, 5, 0)));
        Assert.Equal(DocStatus.Posted, bought.Status);                 // free goods from a supplier are fine
        Assert.Equal(5, await api.StockAsync(unpriced));
        return (shop, priced, unpriced);
    }

    [DbFact]
    public async Task A_sales_invoice_with_a_zero_line_saves_as_a_draft_but_will_not_post()
    {
        var (shop, priced, unpriced) = await SetUpStockAsync();
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");

        var draft = await api.PostAsync<TradeDocumentDto>("docs", Doc(DocType.SalesInvoice, shop, customer.Id, api.Today,
            Line(priced, 1, 600), Line(unpriced, 2, 0), Line(priced, 1, 600) with { DiscountPercent = 100 }));
        Assert.Equal(DocStatus.Draft, draft.Status);                   // a draft may wait for its prices

        var refused = Title(await api.PostRefusedAsync($"docs/{draft.Id}/post"));
        Assert.StartsWith("Line 2 (", refused);                        // every ₹0 line is named, the full discount included
        Assert.Contains(" and line 3 (", refused);
        Assert.Contains("come to ₹0", refused);

        var still = await api.GetAsync<TradeDocumentDto>($"docs/{draft.Id}");
        Assert.Equal(DocStatus.Draft, still.Status);
        Assert.Null(still.DocNo);                                      // no invoice number used up
        Assert.Equal(5, await api.StockAsync(unpriced));               // and no stock moved

        var priceEntered = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(priced, 1, 600), Line(unpriced, 2, 150)));
        Assert.Equal(DocStatus.Posted, priceEntered.Status);
        Assert.Equal(3, await api.StockAsync(unpriced));
    }

    [DbFact]
    public async Task A_counter_bill_with_a_zero_line_is_refused()
    {
        var (shop, priced, unpriced) = await SetUpStockAsync();
        // A counter of its own, so other tests find counter C1 as they expect it.
        var terminal = (await api.PostAsync<PosTerminalDto>("pos/terminals", new PosTerminalDto(0, "Z" + api.Unique("")[..6], api.Unique("Zero test "), shop, null, true, 0))).Id;
        await api.PostAsync<JsonElement>("pos/shifts", new { terminalId = terminal, openingCash = 0 });

        var bill = Doc(DocType.SalesInvoice, shop, null, api.Today, Line(priced, 1, 600), Line(unpriced, 1, 0)) with
        {
            Channel = SalesChannel.Counter, TerminalId = terminal, PriceIncludesTax = true, Payments = [new PaymentDto(PaymentMode.Cash, 600, null)],
        };
        var refused = Title(await api.PostRefusedAsync("pos/checkout", bill));
        Assert.StartsWith("Line 2 (", refused);
        Assert.Contains("comes to ₹0", refused);
        Assert.Equal(5, await api.StockAsync(unpriced));
    }
}
