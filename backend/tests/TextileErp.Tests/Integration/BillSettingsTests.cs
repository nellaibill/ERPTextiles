using System.Net;
using System.Net.Http.Json;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>How bills print: shop logo, Tamil second line, UPI ID, roll width and what each bill shows.</summary>
[Collection("api")]
public class BillSettingsTests(ApiFixture api)
{
    [DbFact]
    public async Task Bill_settings_keep_tamil_logo_upi_and_switches_and_refuse_bad_values()
    {
        var company = await api.GetAsync<CompanyDto>("admin/company");
        try
        {
            const string logo = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
            var wanted = company with
            {
                Tagline = "தரத்தின் தாயகம்", LogoDataUrl = logo, UpiId = "chinnathurai@okaxis", ReceiptWidthMm = 58,
                BillShowBiller = false, BillShowSalesman = true, BillShowItemCode = true, BillShowHsn = false, BillShowLineTax = true,
                BillHsnSummary = false, BillShowInclusiveNote = false, BillCopyLabel = "Customer Copy",
            };
            var r = await api.Client.PutAsJsonAsync("admin/company", wanted, Json);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

            var saved = await api.GetAsync<CompanyDto>("admin/company");
            Assert.Equal(("தரத்தின் தாயகம்", logo, "chinnathurai@okaxis", 58, "Customer Copy"),
                (saved.Tagline, saved.LogoDataUrl, saved.UpiId, saved.ReceiptWidthMm, saved.BillCopyLabel));
            // Switches that are off stay off.
            Assert.Equal((false, true, true, false, true, false, false),
                (saved.BillShowBiller, saved.BillShowSalesman, saved.BillShowItemCode, saved.BillShowHsn, saved.BillShowLineTax, saved.BillHsnSummary, saved.BillShowInclusiveNote));

            foreach (var bad in new[]
                     {
                         company with { UpiId = "pay me" },
                         company with { LogoDataUrl = "data:text/html;base64,PHNjcmlwdD4=" },
                         company with { LogoDataUrl = "data:image/png;base64," + new string('A', BillLogo.MaxLength) },
                         company with { ReceiptWidthMm = 70 },
                     })
            {
                var refused = await api.Client.PutAsJsonAsync("admin/company", bad, Json);
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            }
        }
        finally
        {
            await api.Client.PutAsJsonAsync("admin/company", company, Json);
        }
    }

    [DbFact]
    public async Task Bill_shows_who_made_it_and_each_items_salesman_code()
    {
        var alagappan = await api.PostAsync<SalesmanDto>("masters/salesmen", new SalesmanDto(0, api.Unique("N"), "Alagappan", null, 0, true, 0));
        var priya = await api.PostAsync<SalesmanDto>("masters/salesmen", new SalesmanDto(0, api.Unique("N"), "Priya", null, 0, true, 0));
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 900, sale: 1450);
        var variant = item.Variants[0].Id;
        var shop = await api.ShowroomAsync();
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(variant, 5, 900)));
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");

        // Priya sold the first piece; the second follows the bill's salesman.
        var bill = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today,
            Line(variant, 1, 1450) with { SalesmanId = priya.Id }, Line(variant, 1, 1450)) with { SalesmanId = alagappan.Id });

        Assert.Equal(priya.Code, bill.Lines[0].SalesmanCode);
        Assert.Equal(alagappan.Code, bill.Lines[1].SalesmanCode);
        Assert.Equal("Alagappan", bill.SalesmanName);
        Assert.False(string.IsNullOrWhiteSpace(bill.BilledBy));
    }
}
