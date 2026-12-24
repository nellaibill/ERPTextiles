using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TextileErp.Application.Admin;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Go-live safeguards: GST-safe document numbers and the first password change.</summary>
[Collection("api")]
public class SafeguardTests(ApiFixture api)
{
    [DbFact]
    public async Task A_new_user_can_only_change_the_starting_password_until_they_do()
    {
        var roleId = await api.IdAsync("roles", "name", "Cashier");
        var branchId = await api.ScalarAsync<long>("SELECT MIN(id) FROM branches");
        var username = api.Unique("cashier").ToLowerInvariant();
        await api.PostAsync<UserDto>("admin/users",
            new UserDto(0, username, "Test cashier", roleId, null, [branchId], branchId, true, null, "Start@123", 0));

        using var c = api.NewClient(await api.LoginAsync(username, "Start@123"));
        var refused = await c.GetAsync("masters/items");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("Change your password", await refused.Content.ReadAsStringAsync());

        var changed = await c.PostAsJsonAsync("auth/change-password", new { currentPassword = "Start@123", newPassword = "Mine@2026" }, Json);
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());

        // The same sign-in carries on at once: the screen doesn't make the user sign in again.
        var allowed = await c.GetAsync("masters/items");
        Assert.True(allowed.IsSuccessStatusCode, await allowed.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task Number_series_refuse_numbers_gst_would_reject()
    {
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 150);
        var shop = await api.ShowroomAsync();
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var bill = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today, Line(item.Variants[0].Id, 2, 100)));
        var quote = await api.PostDocAsync(Doc(DocType.Quotation, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 1, 150)));
        Assert.True(bill.DocNo!.Length <= 16, bill.DocNo);

        var year = FinancialYear.For(api.Today).code;
        var branch = await api.ScalarAsync<long>("SELECT branch_id FROM trade_documents WHERE id = $1", bill.Id);
        var all = await api.GetAsync<List<NumberSeriesDto>>("admin/number-series");
        var pi = all.Single(s => s.DocCode == "PI" && s.FinancialYear == year && s.BranchId == branch);
        var qt = all.Single(s => s.DocCode == "QT" && s.FinancialYear == year && s.BranchId == branch);

        async Task<string> Refused(NumberSeriesUpdate change)
        {
            var r = await api.Client.PutAsJsonAsync($"admin/number-series/{pi.Id}", change, Json);
            var text = await r.Content.ReadAsStringAsync();
            Assert.True(r.StatusCode == HttpStatusCode.BadRequest, $"Expected a refusal, got {(int)r.StatusCode}: {text}");
            return text;
        }

        // PURCHASE/26-27/00002 is 20 characters.
        Assert.Contains("16", await Refused(new NumberSeriesUpdate("PURCHASE", pi.NextNumber, 5)));
        // Going back would issue a number twice.
        Assert.Contains("can't go back", await Refused(new NumberSeriesUpdate(pi.Prefix, pi.NextNumber - 1, pi.Padding)));
        // Two series with one prefix would issue the same numbers.
        Assert.Contains("already used", await Refused(new NumberSeriesUpdate(qt.Prefix, pi.NextNumber, pi.Padding)));

        // Saving a series unchanged is fine.
        var same = await api.Client.PutAsJsonAsync($"admin/number-series/{pi.Id}", new NumberSeriesUpdate(pi.Prefix, pi.NextNumber, pi.Padding), Json);
        Assert.True(same.IsSuccessStatusCode, await same.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task The_database_refuses_a_document_number_used_twice()
    {
        var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 100, sale: 150);
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var shop = await api.ShowroomAsync();
        var first = await api.PostDocAsync(Doc(DocType.Quotation, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 1, 150)));
        var second = await api.PostDocAsync(Doc(DocType.Quotation, shop, customer.Id, api.Today, Line(item.Variants[0].Id, 1, 150)));

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            api.ScalarAsync<int>("UPDATE trade_documents SET doc_no = $1 WHERE id = $2 RETURNING 1", first.DocNo!, second.Id));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
    }

    [DbFact]
    public async Task Each_branch_gets_its_own_numbers()
    {
        var code = api.Unique("B")[..8];
        var other = await api.PostAsync<BranchDto>("masters/branches", new BranchDto(0, code, api.Unique("Branch "), null, null, null, null, null, false, 0));
        var main = await api.ScalarAsync<long>("SELECT MIN(id) FROM branches");

        using var scope = api.Scope();
        var series = scope.ServiceProvider.GetRequiredService<NumberSeriesService>();
        var fy = await scope.ServiceProvider.GetRequiredService<FinancialYearService>().ForDateAsync(api.Today, default);

        var atMain = await series.NextAsync("ZT", main, fy, default);
        var atOther = await series.NextAsync("ZT", other.Id, fy, default);

        Assert.StartsWith("ZT/", atMain);
        Assert.Matches(@"^ZT\d+/", atOther);
        Assert.NotEqual(atMain, atOther);
        Assert.True(atOther.Length <= 16, atOther);
    }
}
