using System.Net;
using System.Net.Http.Json;
using TextileErp.Application.Admin;
using TextileErp.Application.Inventory;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using TextileErp.Domain;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>A shop starting from nothing: the getting-started checklist, and price tags for a whole entry.</summary>
[Collection("api")]
public class GettingStartedTests(ApiFixture api)
{
    [DbFact]
    public async Task Every_size_of_an_entry_comes_back_at_once_for_its_price_tags()
    {
        var kurta = await api.PostAsync<ItemDto>("masters/items", new ItemDto(0, null, api.Unique("Kurta "), null,
            await api.IdAsync("categories", "name", "Readymade - Men"), null, null, null, null, "6205", await api.IdAsync("uoms", "code", "PCS"), null,
            await api.IdAsync("tax_groups", "name", "Apparel & made-ups (value based)"), null, ItemKind.Piece, false, 0, true,
            [new VariantDto(0, null, null, "M", "Blue", 999, 899, 800, 500, true), new VariantDto(0, null, null, "L", "Blue", 999, 899, 800, 500, true)], 0));
        var fabric = await api.CreateItemAsync("GST 5% (fabrics)", 100, 150, ItemKind.Fabric, "MTR");
        var ids = kurta.Variants.Select(v => v.Id).Append(fabric.Variants[0].Id).ToList();

        // Junk and repeats in the list are ignored.
        var got = await api.GetAsync<List<VariantInfo>>($"masters/variants/by-ids?ids={string.Join(",", ids)},{ids[0]},x,,0");
        Assert.Equal(ids.Order(), got.Select(v => v.VariantId).Order());
        var sizes = got.Where(v => v.ItemId == kurta.Id).OrderBy(v => v.Size).ToList();
        Assert.Equal(["L", "M"], sizes.Select(v => v.Size));
        Assert.All(sizes, v => Assert.Equal((ItemKind.Piece, 999m), (v.Kind, v.Mrp)));
        Assert.Equal(2, sizes.Select(v => v.Barcode).Distinct().Count(b => !string.IsNullOrEmpty(b)));
        Assert.Equal(ItemKind.Fabric, got.Single(v => v.ItemId == fabric.Id).Kind);

        Assert.Empty(await api.GetAsync<List<VariantInfo>>("masters/variants/by-ids?ids="));
        var tooMany = await api.Client.GetAsync($"masters/variants/by-ids?ids={string.Join(",", Enumerable.Range(1, 1001))}");
        Assert.False(tooMany.IsSuccessStatusCode);
        Assert.Contains("1,000", await tooMany.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task The_checklist_follows_a_new_shop_to_its_first_bill()
    {
        var shop = await api.ShowroomAsync();
        var item = await api.CreateItemAsync("GST 5% (fabrics)", 400, 700);

        // The shelves counted as opening stock.
        var journal = await api.PostAsync<StockJournalDto>("inventory/journals", new StockJournalDto(0, StockJournalKind.Opening, null, api.Today, shop, null,
            null, null, DocStatus.Draft, "Counted on the first day",
            [new StockJournalLineDto(0, item.Variants[0].Id, null, null, null, false, null, null, null, 5, null, 400, null, null, null)], 0));
        await api.PostAsync<StockJournalDto>($"inventory/journals/{journal.Id}/post");

        // A customer who owed money on the day the shop started.
        await api.PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, api.Unique("Old customer "), PartyType.Customer, null, null, "33",
            null, null, null, null, null, null, 0, 30, null, null, null, 2500, true, 0));

        var status = await api.GetAsync<GettingStartedDto>("admin/getting-started");
        Assert.True(status.Items > 0);
        Assert.True(status.StockEntered);
        Assert.True(status.PartiesWithBalance > 0);
        Assert.True(status.Users >= 1);

        // Shop details are done when the name is the shop's own and the GSTIN (or state) and address are filled in.
        var company = await api.GetAsync<CompanyDto>("admin/company");
        var filled = company.Name.Trim() != GettingStartedService.PlaceholderShopName
                     && (!string.IsNullOrWhiteSpace(company.Gstin) || !string.IsNullOrWhiteSpace(company.StateCode))
                     && !string.IsNullOrWhiteSpace(company.Address);
        Assert.Equal(filled, status.ShopDetails);

        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 1, 700)));
        Assert.True((await api.GetAsync<GettingStartedDto>("admin/getting-started")).FirstBill);
    }

    [DbFact]
    public async Task Counter_staff_do_not_see_the_owners_checklist()
    {
        var roleId = await api.IdAsync("roles", "name", "Cashier");
        var branchId = await api.ScalarAsync<long>("SELECT MIN(id) FROM branches");
        var username = api.Unique("counter").ToLowerInvariant();
        var first = "First@" + Random.Shared.Next(1000, 9999);
        await api.PostAsync<UserDto>("admin/users", new UserDto(0, username, "Counter staff", roleId, null, [branchId], branchId, true, null, first, 0));
        using var c = api.NewClient(await api.LoginAsync(username, first));
        var changed = await c.PostAsJsonAsync("auth/change-password", new { currentPassword = first, newPassword = "Own@" + Random.Shared.Next(10000, 99999) }, Json);
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("admin/getting-started")).StatusCode);
    }
}
