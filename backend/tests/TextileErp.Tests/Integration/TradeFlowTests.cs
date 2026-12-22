using System.Text.Json;
using TextileErp.Application.Accounts;
using TextileErp.Application.Trade;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Purchase, sales, counter billing and accounts through the real API and database.</summary>
[Collection("api")]
public class TradeFlowTests(ApiFixture api)
{
    [DbFact]
    public async Task Purchase_and_sales_move_stock_charge_the_right_gst_and_post_balanced_entries()
    {
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 400, sale: 600);
        var variant = item.Variants[0].Id;
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var local = await api.CreatePartyAsync(PartyType.Customer, "33");     // same state as the company
        var outstation = await api.CreatePartyAsync(PartyType.Customer, "29");
        var shop = await api.ShowroomAsync();

        var pi = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(variant, 10, 400)));
        Assert.Equal(DocStatus.Posted, pi.Status);
        Assert.Equal((4000m, 100m, 100m, 0m, 4200m), (pi.TaxableAmount, pi.Cgst, pi.Sgst, pi.Igst, pi.NetAmount));
        Assert.Equal(10, await api.StockAsync(variant));
        Assert.Equal(0, await api.LedgerDifferenceAsync(pi));
        Assert.Equal(100m, await api.AccountAmountAsync(pi, "IN_CGST"));
        Assert.Equal(-4200m, await api.AccountAmountAsync(pi, "CREDITORS"));

        var si = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, local.Id, api.Today, Line(variant, 3, 600)));
        Assert.False(si.IsInterState);
        Assert.Equal((1800m, 45m, 45m, 0m, 1890m), (si.TaxableAmount, si.Cgst, si.Sgst, si.Igst, si.NetAmount));
        Assert.False(string.IsNullOrEmpty(si.DocNo));
        Assert.Equal(7, await api.StockAsync(variant));
        Assert.Equal(0, await api.LedgerDifferenceAsync(si));
        Assert.Equal(1890m, await api.AccountAmountAsync(si, "DEBTORS"));
        Assert.Equal(-1800m, await api.AccountAmountAsync(si, "SALES"));

        var inter = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, outstation.Id, api.Today, Line(variant, 2, 600)));
        Assert.True(inter.IsInterState);
        Assert.Equal((0m, 0m, 60m, 1260m), (inter.Cgst, inter.Sgst, inter.Igst, inter.NetAmount));
        Assert.Equal(-60m, await api.AccountAmountAsync(inter, "OUT_IGST"));
        Assert.Equal(5, await api.StockAsync(variant));

        // Cancelling reverses both the stock and the books.
        var cancelled = await api.PostAsync<TradeDocumentDto>($"docs/{si.Id}/cancel", new CancelRequest("Test: wrong customer"));
        Assert.Equal(DocStatus.Cancelled, cancelled.Status);
        Assert.Equal(8, await api.StockAsync(variant));
        Assert.Equal(0m, await api.AccountAmountAsync(si, "DEBTORS"));
        Assert.Equal(0m, await api.AccountAmountAsync(si, "SALES"));
        Assert.True(await api.LedgerLinesAsync(si) > 0);   // reversed, not deleted: the audit trail stays

        // A posted document cannot be edited or posted twice.
        await api.PostRefusedAsync($"docs/{pi.Id}/post");

        // The whole ledger still balances.
        Assert.Equal(0m, await api.ScalarAsync<decimal>("SELECT COALESCE(SUM(debit - credit), 0) FROM ledger_entries"));
    }

    [DbFact]
    public async Task Sales_return_brings_stock_back_and_credits_the_customer()
    {
        var item = await api.CreateItemAsync("GST 12%", purchase: 100, sale: 250);
        var variant = item.Variants[0].Id;
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(variant, 5, 100)));
        var si = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(variant, 4, 250)));

        var ret = await api.GetAsync<TradeDocumentDto>($"docs/{si.Id}/convert?to=SalesReturn");
        ret = ret with { Lines = [ret.Lines[0] with { Qty = 1 }] };
        var sr = await api.PostDocAsync(ret);
        Assert.Equal(280m, sr.NetAmount);                  // 250 + 12%
        Assert.Equal(2, await api.StockAsync(variant));    // 5 - 4 + 1
        Assert.Equal(-280m, await api.AccountAmountAsync(sr, "DEBTORS"));
        Assert.Equal(0, await api.LedgerDifferenceAsync(sr));

        // Returning more than was sold is refused.
        var again = await api.GetAsync<TradeDocumentDto>($"docs/{si.Id}/convert?to=SalesReturn");
        again = again with { Lines = [again.Lines[0] with { Qty = 4 }] };
        var draft = await api.PostAsync<TradeDocumentDto>("docs", again);
        await api.PostRefusedAsync($"docs/{draft.Id}/post");
    }

    [DbFact]
    public async Task Parallel_postings_get_unique_consecutive_invoice_numbers()
    {
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 50, sale: 80);
        var variant = item.Variants[0].Id;
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(variant, 100, 50)));

        var drafts = new List<TradeDocumentDto>();
        for (var i = 0; i < 8; i++) drafts.Add(await api.PostAsync<TradeDocumentDto>("docs", Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(variant, 1, 80))));

        // Eight counters pressing "post" at the same moment.
        var clients = drafts.Select(_ => api.NewClient(api.Client.DefaultRequestHeaders.Authorization!.Parameter)).ToList();
        var posted = await Task.WhenAll(drafts.Select((d, i) => api.PostAsync<TradeDocumentDto>($"docs/{d.Id}/post", null, clients[i])));

        var numbers = posted.Select(p => p.DocNo!).ToList();
        Assert.Equal(8, numbers.Distinct().Count());
        var serials = numbers.Select(n => long.Parse(new string(n.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray()))).Order().ToList();
        Assert.Equal(Enumerable.Range((int)serials[0], 8).Select(x => (long)x), serials);   // no gaps
        Assert.Equal(92, await api.StockAsync(variant));
    }

    [DbFact]
    public async Task Counter_bill_needs_an_open_shift_and_exact_payment()
    {
        var item = await api.CreateItemAsync("Apparel & made-ups (value based)", purchase: 300, sale: 649);
        var variant = item.Variants[0].Id;
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(variant, 3, 300)));
        var terminal = await api.IdAsync("pos_terminals", "code", "C1");
        var bill = Doc(DocType.SalesInvoice, shop, null, api.Today, Line(variant, 2, 649)) with
        {
            Channel = SalesChannel.Counter, TerminalId = terminal, PartyName = "Walk-in", PriceIncludesTax = true,
        };

        var noShift = await api.PostRefusedAsync("pos/checkout", bill with { Payments = [new PaymentDto(PaymentMode.Cash, 1298, null)] });
        Assert.Contains("shift", noShift, StringComparison.OrdinalIgnoreCase);

        await api.PostAsync<JsonElement>("pos/shifts", new { terminalId = terminal, openingCash = 1000 });
        var calc = await api.PostAsync<TradeDocumentDto>("docs/calculate", bill);
        Assert.Equal(1298m, calc.NetAmount);       // shelf price includes GST
        Assert.Equal(5, calc.Lines[0].TaxRate);    // ₹649 is under the ₹2,500 apparel limit
        await api.PostRefusedAsync("pos/checkout", bill with { Payments = [new PaymentDto(PaymentMode.Cash, 1000, null)] });

        var paid = await api.PostAsync<TradeDocumentDto>("pos/checkout", bill with
        {
            Payments = [new PaymentDto(PaymentMode.Cash, 798, null), new PaymentDto(PaymentMode.Upi, 500, "UPI-TEST")],
            Tendered = 1000,
        });
        Assert.Equal(DocStatus.Posted, paid.Status);
        Assert.Equal(202m, paid.ChangeGiven);
        Assert.Equal(798m, await api.AccountAmountAsync(paid, "CASH"));
        Assert.Equal(500m, await api.AccountAmountAsync(paid, "UPI"));
        Assert.Equal(0, await api.LedgerDifferenceAsync(paid));
        Assert.Equal(1, await api.StockAsync(variant));

        // Stock cannot go below zero (the default company setting): 2 more when 1 is left is refused, and nothing is saved.
        var shortage = await api.PostRefusedAsync("pos/checkout", bill with { Payments = [new PaymentDto(PaymentMode.Cash, 1298, null)] });
        Assert.Contains("stock", shortage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await api.StockAsync(variant));
    }

    [DbFact]
    public async Task Vouchers_must_balance_and_receipts_reduce_what_the_customer_owes()
    {
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 200);
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(item.Variants[0].Id, 5, 100)));
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 5, 200)));   // 1,050 owed

        var expense = await api.IdAsync("ledger_accounts", "code", "GENERAL_EXP");
        var cash = await api.IdAsync("ledger_accounts", "code", "CASH");
        var bank = await api.IdAsync("ledger_accounts", "code", "BANK");
        var unbalanced = new VoucherDto(0, VoucherType.Journal, null, api.Today, DocStatus.Draft, null, null, null, null, null, 0, null, null, "test",
            [new VoucherLineDto(expense, null, null, null, 100, 0, null), new VoucherLineDto(0, null, customer.Id, null, 0, 90, null)], null, null, 0);
        Assert.Contains("must be equal", await api.PostRefusedAsync("accounts/vouchers", unbalanced));

        var receipt = await api.PostAsync<VoucherDto>("accounts/vouchers", new VoucherDto(0, VoucherType.Receipt, null, api.Today, DocStatus.Draft,
            bank, null, customer.Id, null, null, 1000, PaymentMode.Bank, "NEFT-1", null, [], null, null, 0));
        Assert.Equal(DocStatus.Posted, receipt.Status);
        var standing = await api.GetAsync<JsonElement>($"docs/party-standing?partyId={customer.Id}");
        Assert.Equal(50m, standing.GetProperty("balance").GetDecimal());

        await api.PostAsync<VoucherDto>($"accounts/vouchers/{receipt.Id}/cancel", new { reason = "Test: bounced" });
        standing = await api.GetAsync<JsonElement>($"docs/party-standing?partyId={customer.Id}");
        Assert.Equal(1050m, standing.GetProperty("balance").GetDecimal());

        // Cash to cash is not a contra.
        await api.PostRefusedAsync("accounts/vouchers", new VoucherDto(0, VoucherType.Contra, null, api.Today, DocStatus.Draft, cash, null, null, null,
            cash, 10, null, null, null, [], null, null, 0));
        Assert.Equal(0m, await api.ScalarAsync<decimal>("SELECT COALESCE(SUM(debit - credit), 0) FROM ledger_entries"));
    }
}
