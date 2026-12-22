using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClosedXML.Excel;
using TextileErp.Application.Reports;
using TextileErp.Application.Setup;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

[Collection("api")]
public class ImportAndReportTests(ApiFixture api)
{
    private async Task<ImportResult> UploadAsync(string kind, byte[] xlsx, bool commit)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "import.xlsx");
        var r = await api.Client.PostAsync($"admin/import/{kind}?commit={commit.ToString().ToLowerInvariant()}", form);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<ImportResult>(Json))!;
    }

    private static byte[] Fill(byte[] template, params string[][] rows)
    {
        using var wb = new XLWorkbook(new MemoryStream(template));
        var ws = wb.Worksheets.First();
        ws.Rows(2, ws.LastRowUsed()!.RowNumber()).Delete();   // drop the example row and the note
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 2, c + 1).Value = rows[r][c];
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [DbFact]
    public async Task Item_import_checks_without_saving_then_saves_and_updates()
    {
        var template = await api.Client.GetByteArrayAsync("admin/import/Items/template");
        var code = api.Unique("IMP");
        string[] Row(string size, string sale) =>
            [code, "Imported Kurta", "New Import Category", "", "Cotton", "6211", "PCS", "Apparel & made-ups (value based)", "Piece", "N", "2",
             size, "Blue", "", "", "", sale, "", "500"];
        var sheet = Fill(template, Row("M", "999"), Row("L", "1049"));

        var check = await UploadAsync("Items", sheet, commit: false);
        Assert.Empty(check.Errors);
        Assert.False(check.Committed);
        Assert.Equal(1, check.Created);
        Assert.Contains(check.Notes, n => n.Contains("New Import Category"));
        Assert.Equal(0, await api.ScalarAsync<int>("SELECT COUNT(*) FROM items WHERE code = $1", code));
        Assert.Equal(0, await api.ScalarAsync<int>("SELECT COUNT(*) FROM categories WHERE name = 'New Import Category'"));

        var saved = await UploadAsync("Items", sheet, commit: true);
        Assert.True(saved.Committed);
        var itemId = await api.ScalarAsync<long>("SELECT id FROM items WHERE code = $1", code);
        Assert.Equal(2, await api.ScalarAsync<int>("SELECT COUNT(*) FROM item_variants WHERE item_id = $1", itemId));

        // Loading the sheet again updates the same item and variants: no duplicates.
        var again = await UploadAsync("Items", Fill(template, Row("M", "899"), Row("L", "1049")), commit: true);
        Assert.Equal((0, 1), (again.Created, again.Updated));
        Assert.Equal(2, await api.ScalarAsync<int>("SELECT COUNT(*) FROM item_variants WHERE item_id = $1", itemId));
        Assert.Equal(899m, await api.ScalarAsync<decimal>("SELECT sale_price FROM item_variants WHERE item_id = $1 AND size = 'M'", itemId));
    }

    [DbFact]
    public async Task One_bad_row_stops_the_whole_import()
    {
        var template = await api.Client.GetByteArrayAsync("admin/import/Parties/template");
        var good = api.Unique("Good Party ");
        var sheet = Fill(template,
            ["", good, "Customer", "", "", "33", "", "", "", "", "", "", "0", "30", "1000", "Dr"],
            ["", "Typo Traders", "Customer", "33ABCDE1234F1Z5", "", "33", "", "", "", "", "", "", "", "", "", ""]);   // wrong check character

        var result = await UploadAsync("Parties", sheet, commit: true);
        Assert.False(result.Committed);
        var error = Assert.Single(result.Errors);
        Assert.Equal(3, error.Row);
        Assert.Contains("GSTIN", error.Message);
        Assert.Equal(0, await api.ScalarAsync<int>("SELECT COUNT(*) FROM parties WHERE name = $1", good));
    }

    [DbFact]
    public async Task Every_report_runs_and_exports()
    {
        // Some data for the reports to work on.
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 150);
        var shop = await api.ShowroomAsync();
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var customer = await api.CreatePartyAsync(PartyType.Customer, "29");
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(item.Variants[0].Id, 10, 100)));
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 4, 150)));

        var ids = new Dictionary<string, long>
        {
            ["party"] = customer.Id, ["customer"] = customer.Id, ["supplier"] = supplier.Id, ["location"] = shop,
            ["account"] = await api.IdAsync("ledger_accounts", "code", "SALES"), ["item"] = item.Variants[0].Id,
        };
        var reports = await api.GetAsync<List<ReportInfo>>("reports");
        Assert.True(reports.Count >= 20, $"only {reports.Count} reports");

        var failures = new List<string>();
        foreach (var report in reports)
        {
            // Fill every party, account, item and location filter, which also gives the ledger the account it needs.
            var query = string.Join("&", report.Params
                .Where(p => p.Default is null && ids.ContainsKey(p.Type) && !(report.Key == "ledger" && p.Type == "party"))
                .Select(p => $"{p.Name}={ids[p.Type]}"));
            var r = await api.Client.GetAsync($"reports/{report.Key}?{query}");
            if (!r.IsSuccessStatusCode) { failures.Add($"{report.Key}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}"); continue; }
            var result = (await r.Content.ReadFromJsonAsync<ReportResult>(Json))!;
            if (result.Columns.Count == 0) failures.Add($"{report.Key}: no columns");
        }
        Assert.Empty(failures);

        // The ledger without an account or party is refused with a message, not an error.
        var noAccount = await api.Client.GetAsync("reports/ledger");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, noAccount.StatusCode);

        var excel = await api.Client.GetByteArrayAsync("reports/trial-balance/excel");
        Assert.Equal((byte)'P', excel[0]);   // .xlsx is a zip: starts with "PK"
        Assert.Equal((byte)'K', excel[1]);
    }
}
