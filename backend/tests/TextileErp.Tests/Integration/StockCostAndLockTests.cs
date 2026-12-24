using System.Net.Http.Json;
using System.Text.Json;
using TextileErp.Application.Reports;
using TextileErp.Application.Setup;
using TextileErp.Application.Trade;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Stock valued at weighted-average cost, and the books lock for months whose GST returns are filed.</summary>
[Collection("api")]
public class StockCostAndLockTests(ApiFixture api)
{
    private Task<decimal> AvgCostAsync(long variantId) =>
        api.ScalarAsync<decimal>("SELECT avg_cost FROM item_variants WHERE id = $1", variantId);

    /// <summary>The item's row in the stock summary on a date: (quantity, cost rate, stock value).</summary>
    private async Task<(decimal Qty, decimal Rate, decimal Value)> StockRowAsync(string sku, DateOnly asOf)
    {
        var r = await api.Client.GetAsync($"reports/stock-summary?asOf={asOf:yyyy-MM-dd}&showZero=true");
        r.EnsureSuccessStatusCode();
        var report = (await r.Content.ReadFromJsonAsync<ReportResult>(Json))!;
        var row = report.Rows.Select(x => JsonSerializer.SerializeToElement(x, Json)).Single(x => x.GetProperty("sku").GetString() == sku);
        return (row.GetProperty("qty").GetDecimal(), row.GetProperty("rate").GetDecimal(), row.GetProperty("value").GetDecimal());
    }

    [DbFact]
    public async Task Stock_is_valued_at_weighted_average_cost()
    {
        var day = api.Today.AddDays(-2);
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 200);
        var (variant, sku) = (item.Variants[0].Id, item.Variants[0].Sku);
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var buyer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();

        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, day, Line(variant, 10, 100)));
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, day, Line(variant, 10, 120)));
        Assert.Equal(110m, await AvgCostAsync(variant));   // (10 x 100 + 10 x 120) / 20

        // A sale costs the goods at the average, not at the latest price.
        var si = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, day, Line(variant, 5, 200)));
        Assert.Equal(550m, (await api.PostAsync<DocProfit>("docs/profit", si)).Cost);
        Assert.Equal((15m, 110m, 1650m), await StockRowAsync(sku, day));

        // A dearer purchase today moves today's average, but not the stock value of a day already gone.
        var pi = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(variant, 10, 200)));
        Assert.Equal(146m, await AvgCostAsync(variant));   // (15 x 110 + 10 x 200) / 25
        Assert.Equal((15m, 110m, 1650m), await StockRowAsync(sku, day));
        Assert.Equal((25m, 146m, 3650m), await StockRowAsync(sku, api.Today));

        // Goods sent back to the supplier take their own cost out; cancelling the return puts it back.
        var ret = await api.GetAsync<TradeDocumentDto>($"docs/{pi.Id}/convert?to=PurchaseReturn");
        var pr = await api.PostDocAsync(ret with { Lines = [ret.Lines[0] with { Qty = 5 }] });
        Assert.Equal(132.5m, await AvgCostAsync(variant)); // (25 x 146 - 5 x 200) / 20
        Assert.Equal((20m, 132.5m, 2650m), await StockRowAsync(sku, api.Today));
        await api.PostAsync<TradeDocumentDto>($"docs/{pr.Id}/cancel", new CancelRequest("Test: goods kept"));
        Assert.Equal(146m, await AvgCostAsync(variant));
        Assert.Equal((25m, 146m, 3650m), await StockRowAsync(sku, api.Today));

        // Selling everything leaves no stock value behind.
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 25, 200)));
        var (left, _, value) = await StockRowAsync(sku, api.Today);
        Assert.Equal((0m, 0m), (left, value));
    }

    [DbFact]
    public async Task Locked_and_future_days_take_no_entries()
    {
        var locked = api.Today.AddDays(-100);
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 200);
        var variant = item.Variants[0].Id;
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var buyer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(variant, 20, 100)));
        var filed = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, locked, Line(variant, 1, 200)));

        // A bill can't be dated after today.
        var tomorrow = await api.PostAsync<TradeDocumentDto>("docs", Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today.AddDays(1), Line(variant, 1, 200)));
        Assert.Contains("future", await api.PostRefusedAsync($"docs/{tomorrow.Id}/post"));

        Assert.Contains("after today", await PutRefusedAsync("admin/books-lock", new BooksLock(api.Today.AddDays(1))));
        (await api.Client.PutAsJsonAsync("admin/books-lock", new BooksLock(locked), Json)).EnsureSuccessStatusCode();
        try
        {
            Assert.Equal(locked, (await api.GetAsync<BooksLock>("admin/books-lock")).LockedUpTo);

            // Nothing dated on or before the lock is posted or cancelled.
            var late = await api.PostAsync<TradeDocumentDto>("docs", Doc(DocType.SalesInvoice, shop, buyer.Id, locked, Line(variant, 1, 200)));
            Assert.Contains("locked", await api.PostRefusedAsync($"docs/{late.Id}/post"));
            Assert.Contains("locked", await api.PostRefusedAsync($"docs/{filed.Id}/cancel", new CancelRequest("Test: too late")));

            // The day after is open.
            await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, locked.AddDays(1), Line(variant, 1, 200)));
        }
        finally
        {
            (await api.Client.PutAsJsonAsync("admin/books-lock", new BooksLock(null), Json)).EnsureSuccessStatusCode();
        }
        Assert.Null((await api.GetAsync<BooksLock>("admin/books-lock")).LockedUpTo);
    }

    private async Task<string> PutRefusedAsync(string url, object body)
    {
        var r = await api.Client.PutAsJsonAsync(url, body, Json);
        Assert.False(r.IsSuccessStatusCode, $"{url} should have been refused");
        return await r.Content.ReadAsStringAsync();
    }
}
