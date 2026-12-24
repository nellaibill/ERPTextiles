using System.Net.Http.Json;
using System.Text.Json;
using TextileErp.Application.Accounts;
using TextileErp.Application.Masters;
using TextileErp.Application.Messaging;
using TextileErp.Application.Reports;
using TextileErp.Application.Setup;
using TextileErp.Application.Trade;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>E-way bills, profit on a bill, profit by bill and WhatsApp payment reminders.</summary>
[Collection("api")]
public class BillingExtrasTests(ApiFixture api)
{
    private async Task<PartyDto> CustomerWithPinAsync(string state, string pin) =>
        await api.PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, api.Unique("Buyer "), PartyType.Customer, null, null, state,
            "12 Market Road", "Tiruppur", pin, "9876543210", null, null, 0, 30, null, null, null, 0, true, 0));

    private async Task<long> StockedVariantAsync(decimal cost, decimal sale, decimal qty)
    {
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: cost, sale: sale);
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, await api.ShowroomAsync(), supplier.Id, api.Today, Line(item.Variants[0].Id, qty, cost)));
        return item.Variants[0].Id;
    }

    [DbFact]
    public async Task A_posted_invoice_gives_an_eway_bill_file_and_keeps_the_number()
    {
        var variant = await StockedVariantAsync(400, 600, 200);
        var buyer = await CustomerWithPinAsync("33", "641601");
        var shop = await api.ShowroomAsync();
        var si = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 100, 600)));
        Assert.Equal(63000m, si.NetAmount);
        var road = new EwayTransportRequest(TransportMode.Road, 120, "tn 39 ab 1234", "KPN Parcel Service", null, "LR-881", api.Today);

        // Without the shop's PIN code the portal would refuse the file, so the app says what is missing.
        var company = await api.GetAsync<CompanyDto>("admin/company");
        await api.Client.PutAsJsonAsync("admin/company", company with { Pincode = null }, Json);
        Assert.Contains("PIN", await api.PostRefusedAsync($"docs/{si.Id}/eway-bill/file", road));
        var put = await api.Client.PutAsJsonAsync("admin/company", company with { Pincode = "641604", Address = "5 Mill Street", City = "Tiruppur" }, Json);
        put.EnsureSuccessStatusCode();

        Assert.Contains("doesn't look right", await api.PostRefusedAsync($"docs/{si.Id}/eway-bill/file", road with { VehicleNo = "12345" }));
        var file = await api.PostAsync<JsonElement>($"docs/{si.Id}/eway-bill/file", road);
        Assert.False(file.GetProperty("belowThreshold").GetBoolean());
        var bill = file.GetProperty("json").GetProperty("billLists")[0];
        Assert.Equal(si.DocNo, bill.GetProperty("docNo").GetString());
        Assert.Equal(63000m, bill.GetProperty("totInvValue").GetDecimal());
        Assert.Equal(641604, bill.GetProperty("fromPincode").GetInt32());
        Assert.Equal(641601, bill.GetProperty("toPincode").GetInt32());
        Assert.Equal("TN39AB1234", bill.GetProperty("vehicleNo").GetString());
        Assert.Equal(6211, bill.GetProperty("itemList")[0].GetProperty("hsnCode").GetInt32());
        Assert.Equal("PCS", bill.GetProperty("itemList")[0].GetProperty("qtyUnit").GetString());
        Assert.Equal(1500m, bill.GetProperty("cgstValue").GetDecimal());
        var saved = await api.GetAsync<TradeDocumentDto>($"docs/{si.Id}");
        Assert.Equal(("TN39AB1234", "KPN Parcel Service", "LR-881"), (saved.VehicleNo, saved.Transport, saved.LrNo));

        Assert.Contains("12 digits", await PutRefusedAsync($"docs/{si.Id}/eway-bill", new RecordEwayBillRequest("12345678901", api.Today)));
        (await api.Client.PutAsJsonAsync($"docs/{si.Id}/eway-bill", new RecordEwayBillRequest("1234 5678 9012", api.Today), Json)).EnsureSuccessStatusCode();
        saved = await api.GetAsync<TradeDocumentDto>($"docs/{si.Id}");
        Assert.Equal(("123456789012", api.Today), (saved.EwayBillNo, saved.EwayBillDate));

        // One e-way bill number belongs to one invoice.
        var other = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 1, 600)));
        Assert.Contains("already", await PutRefusedAsync($"docs/{other.Id}/eway-bill", new RecordEwayBillRequest("123456789012", api.Today)));
        (await api.Client.DeleteAsync($"docs/{si.Id}/eway-bill")).EnsureSuccessStatusCode();
        Assert.Null((await api.GetAsync<TradeDocumentDto>($"docs/{si.Id}")).EwayBillNo);

        // Only a posted invoice has a number to put on the e-way bill.
        var draft = await api.PostAsync<TradeDocumentDto>("docs", Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 1, 600)));
        Assert.Contains("Post the invoice", await api.PostRefusedAsync($"docs/{draft.Id}/eway-bill/file", road));
    }

    [DbFact]
    public async Task A_delivery_challan_gets_an_eway_bill_with_why_the_goods_go()
    {
        var variant = await StockedVariantAsync(400, 600, 200);
        var jobWorker = await CustomerWithPinAsync("33", "641602");
        var shop = await api.ShowroomAsync();
        var company = await api.GetAsync<CompanyDto>("admin/company");
        (await api.Client.PutAsJsonAsync("admin/company", company with { Pincode = "641604", Address = "5 Mill Street", City = "Tiruppur" }, Json)).EnsureSuccessStatusCode();
        var dc = await api.PostDocAsync(Doc(DocType.DeliveryChallan, shop, jobWorker.Id, api.Today, Line(variant, 100, 600)));
        var road = new EwayTransportRequest(TransportMode.Road, 15, "TN39AB1234", null, null, null, null);

        // A challan says why the goods go: the portal checks it against the challan document type.
        Assert.Contains("why the goods are going", await api.PostRefusedAsync($"docs/{dc.Id}/eway-bill/file", road));
        Assert.Contains("few words", await api.PostRefusedAsync($"docs/{dc.Id}/eway-bill/file", road with { Purpose = ChallanPurpose.Others }));

        var job = (await api.PostAsync<JsonElement>($"docs/{dc.Id}/eway-bill/file", road with { Purpose = ChallanPurpose.JobWork }))
            .GetProperty("json").GetProperty("billLists")[0];
        Assert.Equal(("CHL", 4, dc.DocNo), (job.GetProperty("docType").GetString(), job.GetProperty("subSupplyType").GetInt32(), job.GetProperty("docNo").GetString()));
        var approval = (await api.PostAsync<JsonElement>($"docs/{dc.Id}/eway-bill/file",
            road with { Purpose = ChallanPurpose.Others, PurposeNote = "Sale on approval, invoice to follow" })).GetProperty("json").GetProperty("billLists")[0];
        Assert.Equal((8, "Sale on approval, in"), (approval.GetProperty("subSupplyType").GetInt32(), approval.GetProperty("subSupplyDesc").GetString()));
        Assert.Equal(63000m, approval.GetProperty("totInvValue").GetDecimal());

        (await api.Client.PutAsJsonAsync($"docs/{dc.Id}/eway-bill", new RecordEwayBillRequest("221133445566", api.Today), Json)).EnsureSuccessStatusCode();
        Assert.Equal("221133445566", (await api.GetAsync<TradeDocumentDto>($"docs/{dc.Id}")).EwayBillNo);

        // Quotations and orders don't move goods.
        var so = await api.PostDocAsync(Doc(DocType.SalesOrder, shop, jobWorker.Id, api.Today, Line(variant, 1, 600)));
        Assert.Contains("invoices and delivery challans", await api.PostRefusedAsync($"docs/{so.Id}/eway-bill/file", road));
    }

    [DbFact]
    public async Task A_bill_shows_what_is_still_owed_on_it_after_part_payments()
    {
        var variant = await StockedVariantAsync(400, 600, 200);
        var buyer = await CustomerWithPinAsync("33", "641601");
        var shop = await api.ShowroomAsync();
        var bank = await api.IdAsync("ledger_accounts", "code", "BANK");
        var older = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today.AddDays(-10), Line(variant, 10, 600)));
        Assert.Equal(6300m, (await api.GetAsync<TradeDocumentDto>($"docs/{older.Id}")).BalanceDue);

        // A receipt of 2,000 settles the oldest bill first; a newer bill stays fully owed.
        await api.PostAsync<VoucherDto>("accounts/vouchers", new VoucherDto(0, VoucherType.Receipt, null, api.Today.AddDays(-5), DocStatus.Draft, bank, null,
            buyer.Id, null, null, 2000, PaymentMode.Bank, "UPI 7781", null, [], null, null, 0));
        var newer = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 1, 600)));
        Assert.Equal(4300m, (await api.GetAsync<TradeDocumentDto>($"docs/{older.Id}")).BalanceDue);
        Assert.Equal(630m, (await api.GetAsync<TradeDocumentDto>($"docs/{newer.Id}")).BalanceDue);

        // A cancelled bill neither owes nor takes any of the receipt.
        var wrong = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today.AddDays(-12), Line(variant, 2, 600)));
        await api.PostAsync<TradeDocumentDto>($"docs/{wrong.Id}/cancel", new CancelRequest("Test: billed twice"));
        Assert.Equal(4300m, (await api.GetAsync<TradeDocumentDto>($"docs/{older.Id}")).BalanceDue);
        Assert.Null((await api.GetAsync<TradeDocumentDto>($"docs/{wrong.Id}")).BalanceDue);

        // Paying the rest clears both.
        await api.PostAsync<VoucherDto>("accounts/vouchers", new VoucherDto(0, VoucherType.Receipt, null, api.Today, DocStatus.Draft, bank, null,
            buyer.Id, null, null, 4930, PaymentMode.Bank, "UPI 7790", null, [], null, null, 0));
        Assert.Equal((0m, 0m), ((await api.GetAsync<TradeDocumentDto>($"docs/{older.Id}")).BalanceDue, (await api.GetAsync<TradeDocumentDto>($"docs/{newer.Id}")).BalanceDue));
    }

    [DbFact]
    public async Task The_day_summary_adds_up_the_day_and_goes_to_the_owner()
    {
        // A quiet day of its own, with stock bought that day: what other tests post doesn't land on it.
        var day = api.Today.AddDays(-75);
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 400, sale: 600);
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, day, Line(item.Variants[0].Id, 10, 400)));
        var local = await api.CreatePartyAsync(PartyType.Customer, "33");
        var outside = await CustomerWithPinAsync("29", "560001");
        var url = $"dashboard/day-summary?date={day:yyyy-MM-dd}";
        var before = await api.GetAsync<DaySummary>(url);

        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, local.Id, day, Line(item.Variants[0].Id, 2, 600)));   // 1,200 + CGST 30 + SGST 30
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, outside.Id, day, Line(item.Variants[0].Id, 1, 600))); // 600 + IGST 30 (Karnataka)
        var after = await api.GetAsync<DaySummary>(url);
        Assert.Equal((before.Bills + 2, before.Sales + 1890m, before.Taxable + 1800m), (after.Bills, after.Sales, after.Taxable));
        Assert.Equal((before.Cgst + 30m, before.Sgst + 30m, before.Igst + 30m), (after.Cgst, after.Sgst, after.Igst));
        Assert.Equal(before.Purchases, after.Purchases);
        Assert.Equal(before.OnCredit + 1890m, after.OnCredit);   // wholesale invoices billed without payment are to collect
        Assert.Contains("IGST", after.Text);
        Assert.Contains($"Sales: {after.Bills} bills, {DaySummaryService.Inr(after.Sales)}", after.Text);
        Assert.NotNull(after.Receivable);   // the owner sees what customers owe
        Assert.Contains("Customers owe", after.Text);
        Assert.Equal("₹1,23,456", DaySummaryService.Inr(123456));
        Assert.Equal("₹12,34,567.50", DaySummaryService.Inr(1234567.5m));

        // It goes to the owner's WhatsApp, typed any way.
        var company = await api.GetAsync<CompanyDto>("admin/company");
        Assert.Contains("10-digit", await PutRefusedAsync("admin/company", company with { OwnerPhone = "12345" }));
        (await api.Client.PutAsJsonAsync("admin/company", company with { OwnerPhone = "+91 98765-43210" }, Json)).EnsureSuccessStatusCode();
        Assert.Equal("9876543210", (await api.GetAsync<DaySummary>("dashboard/day-summary")).OwnerPhone);
    }

    [DbFact]
    public async Task Profit_shows_on_the_bill_and_in_profit_by_bill()
    {
        var variant = await StockedVariantAsync(400, 600, 50);
        var buyer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();

        // While billing, the margin uses today's purchase price.
        var draft = Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 10, 600));
        var preview = await api.PostAsync<TradeDocumentDto>("docs/calculate", draft);
        var estimate = await api.PostAsync<DocProfit>("docs/profit", preview);
        Assert.Equal((6000m, 4000m, 2000m, 33.33m, true), (estimate.Taxable, estimate.Cost, estimate.Profit, estimate.MarginPercent, estimate.Estimated));

        var si = await api.PostDocAsync(draft);
        // A later purchase at a higher price doesn't change the profit of a bill already posted.
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(variant, 5, 500)));
        var posted = await api.PostAsync<DocProfit>("docs/profit", si);
        Assert.Equal((4000m, 2000m, false), (posted.Cost, posted.Profit, posted.Estimated));

        var cheap = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 2, 450)));
        var r = await api.Client.GetAsync($"reports/bill-profit?from={api.Today:yyyy-MM-dd}&to={api.Today:yyyy-MM-dd}&partyId={buyer.Id}");
        r.EnsureSuccessStatusCode();
        var report = (await r.Content.ReadFromJsonAsync<ReportResult>(Json))!;
        var rows = report.Rows.Select(x => JsonSerializer.SerializeToElement(x, Json)).ToList();
        Assert.Equal(2, rows.Count);
        // Lowest margin first: the bill sold near cost leads.
        Assert.Equal(cheap.DocNo, rows[0].GetProperty("docNo").GetString());
        // 900 sold, 2 × 411.11 cost: the average of the 40 left at 400 and the 5 bought at 500, not the new price alone.
        Assert.Equal(77.78m, rows[0].GetProperty("profit").GetDecimal());
        Assert.Equal(2000m, rows[1].GetProperty("profit").GetDecimal());
        Assert.Equal(si.Id, rows[1].GetProperty("_doc").GetProperty("id").GetInt64());
    }

    [DbFact]
    public async Task Payment_reminders_list_who_owes_and_remember_who_was_reminded()
    {
        var variant = await StockedVariantAsync(400, 600, 20);
        var buyer = await CustomerWithPinAsync("33", "641601");
        var shop = await api.ShowroomAsync();
        // 30 days' credit: a bill from 40 days ago is 10 days overdue.
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today.AddDays(-40), Line(variant, 2, 600)));
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, buyer.Id, api.Today, Line(variant, 1, 600)));

        var row = (await api.GetAsync<List<PaymentReminderRow>>("reminders/payments")).Single(x => x.PartyId == buyer.Id);
        Assert.Equal((1890m, 1260m, 10, 0, "9876543210"), (row.Balance, row.Overdue, row.DaysOverdue, row.TimesReminded, row.Phone));

        (await api.Client.PostAsJsonAsync("reminders/log", new LogReminderRequest("Payment", buyer.Id, null, 1260m), Json)).EnsureSuccessStatusCode();
        row = (await api.GetAsync<List<PaymentReminderRow>>("reminders/payments")).Single(x => x.PartyId == buyer.Id);
        Assert.Equal(1, row.TimesReminded);
        Assert.NotNull(row.LastReminded);
        await api.PostRefusedAsync("reminders/log", new LogReminderRequest("Spam", buyer.Id, null, 0));
    }

    private async Task<string> PutRefusedAsync(string url, object body)
    {
        var r = await api.Client.PutAsJsonAsync(url, body, Json);
        Assert.False(r.IsSuccessStatusCode, $"{url} should have been refused");
        return await r.Content.ReadAsStringAsync();
    }
}
