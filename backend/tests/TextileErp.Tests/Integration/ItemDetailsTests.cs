using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Extra item details the shop names itself (design no., GSM…): kept on the item, searchable, and printed on bills when asked.</summary>
[Collection("api")]
public class ItemDetailsTests(ApiFixture api)
{
    [DbFact]
    public async Task Extra_item_details_are_searchable_survive_import_and_print_on_bills_when_switched_on()
    {
        var company = await api.GetAsync<CompanyDto>("admin/company");
        var r = await api.Client.PutAsJsonAsync("admin/company", company with { ItemField1 = "Design no.", ItemField2 = "GSM", ShowItemFieldsOnBill = true }, Json);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        try
        {
            var design = api.Unique("DZ-");
            var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 400, sale: 700);
            var put = await api.Client.PutAsJsonAsync($"masters/items/{item.Id}", item with { Field1 = $"  {design} ", Field2 = "80" }, Json);
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
            item = await api.GetAsync<ItemDto>($"masters/items/{item.Id}");
            Assert.Equal((design, "80", (string?)null), (item.Field1, item.Field2, item.Field3));

            // The counter finds it by the design number.
            var found = await api.GetAsync<JsonElement>($"masters/variants?search={design}");
            Assert.Contains(found.EnumerateArray(), v => v.GetProperty("itemId").GetInt64() == item.Id);

            // The bill line carries the details.
            var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
            var shop = await api.ShowroomAsync();
            var bill = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(item.Variants[0].Id, 2, 400)));
            Assert.EndsWith($"(Design no.: {design}, GSM: 80)", bill.Lines[0].Description);

            // Re-importing the item without the detail columns filled keeps them; a filled cell replaces them.
            var template = await api.Client.GetByteArrayAsync("admin/import/Items/template");
            string[] Row(string extra1) =>
                [item.Code!, item.Name, item.CategoryName!, "", "", item.HsnCode, item.UomCode!, item.TaxGroupName!, "Piece", "N", "0",
                 "", "", item.Variants[0].Sku!, "", "", "700", "", "400", extra1, "", ""];
            await UploadAsync(Fill(template, Row("")));
            Assert.Equal(design, (await api.GetAsync<ItemDto>($"masters/items/{item.Id}")).Field1);
            await UploadAsync(Fill(template, Row("DZ-NEW")));
            Assert.Equal(("DZ-NEW", "80"), ((await api.GetAsync<ItemDto>($"masters/items/{item.Id}")).Field1, (await api.GetAsync<ItemDto>($"masters/items/{item.Id}")).Field2));

            // Switched off, bills show the plain item name again.
            await api.Client.PutAsJsonAsync("admin/company", company with { ItemField1 = "Design no.", ItemField2 = "GSM", ShowItemFieldsOnBill = false }, Json);
            var plain = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(item.Variants[0].Id, 1, 400)));
            Assert.DoesNotContain("Design no.", plain.Lines[0].Description);
        }
        finally
        {
            await api.Client.PutAsJsonAsync("admin/company", company, Json);
        }
    }

    private async Task UploadAsync(byte[] xlsx)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "import.xlsx");
        var r = await api.Client.PostAsync("admin/import/Items?commit=true", form);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, text);
        Assert.DoesNotContain("\"row\"", text);
    }

    private static byte[] Fill(byte[] template, params string[][] rows)
    {
        using var wb = new XLWorkbook(new MemoryStream(template));
        var ws = wb.Worksheets.First();
        ws.Rows(2, ws.LastRowUsed()!.RowNumber()).Delete();
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 2, c + 1).Value = rows[r][c];
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
