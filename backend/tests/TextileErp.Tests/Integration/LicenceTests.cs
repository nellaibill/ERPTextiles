using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AllBiz.Licensing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TextileErp.Application.Admin;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>
/// The real API with a licence: its own database and licence folder, trusting a throwaway test key in place of
/// AllBizERP's (so these tests can sign licences). Runs in the "api" collection, one test at a time.
/// </summary>
public sealed class LicensedApiFixture : IAsyncLifetime
{
    private readonly string database = $"textile_erp_lic_{Guid.NewGuid():N}"[..32];
    private WebApplicationFactory<Program>? factory;
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "textile-licence-" + Guid.NewGuid().ToString("N"));
    public HttpClient Admin { get; private set; } = null!;
    public string ConnectionString { get; private set; } = "";
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Server)) return;
        ConnectionString = $"{Server};Database={database}";
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Seed__DemoData", "false");
        var trust = new LicenceTrust("test", key.ExportSubjectPublicKeyInfoPem());
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton(trust);
                s.AddSingleton(new LicenceOptions { Edition = Editions.Textile, Folder = Folder, DevelopmentMode = true });
            });
        });
        using (var first = Client(await LoginAsync("admin", "Admin@123")))
        {
            var r = await first.PostAsJsonAsync("auth/change-password", new { currentPassword = "Admin@123", newPassword = AdminPassword }, Json);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        }
        Admin = Client(await LoginAsync("admin", AdminPassword));
    }

    public async Task DisposeAsync()
    {
        if (factory is null) return;
        Admin.Dispose();
        await factory.DisposeAsync();
        key.Dispose();
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection($"{Server};Database=postgres");
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", c);
        await cmd.ExecuteNonQueryAsync();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }

    public LicenceService Licence => factory!.Services.GetRequiredService<LicenceService>();

    public HttpClient Client(string? token = null, string? device = null)
    {
        var c = factory!.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/api/v1/") });
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (device is not null) c.DefaultRequestHeaders.Add("X-Device-Id", device);
        return c;
    }

    public async Task<HttpResponseMessage> LoginResponseAsync(string user, string password, string? device = null)
    {
        using var c = Client(device: device);
        return await c.PostAsJsonAsync("auth/login", new { username = user, password }, Json);
    }

    public async Task<string> LoginAsync(string user, string password, string? device = null)
    {
        var r = await LoginResponseAsync(user, password, device);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString()!;
    }

    public string Sign(LicenceTier tier, DateOnly? expires = null, string machine = MachineCode.AnyMachine, LicenceLimits? limits = null) =>
        LicenceFile.Create(new LicenceData
        {
            Id = "TEST-" + tier, Customer = "Test Textiles", Edition = Editions.Textile, Tier = tier,
            Plan = expires is null ? LicencePlanKinds.OneTime : LicencePlanKinds.Yearly,
            Limits = limits ?? LicencePlans.DefaultLimits(Editions.Textile, tier),
            Issued = Today.AddDays(-400), Expires = expires, Machine = machine,
        }, key, "test");

    public async Task<LicenceSummary> InstallAsync(string licenceText)
    {
        var r = await Admin.PostAsJsonAsync("licence", new { text = licenceText }, Json);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<LicenceSummary>(Json))!;
    }

    public async Task ExecAsync(string sql)
    {
        await using var c = new NpgsqlConnection(ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<long> IdAsync(string sql)
    {
        await using var c = new NpgsqlConnection(ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<HttpResponseMessage> NewUserAsync(string username)
    {
        var roleId = await IdAsync("SELECT id FROM roles WHERE name = 'Cashier'");
        var branchId = await IdAsync("SELECT MIN(id) FROM branches");
        return await Admin.PostAsJsonAsync("admin/users",
            new UserDto(0, username, "Test " + username, roleId, null, [branchId], branchId, true, null, "Start@123", 0), Json);
    }
}

[Collection("api")]
public class LicenceTests(LicensedApiFixture lic) : IClassFixture<LicensedApiFixture>
{
    private static async Task<string> RefusedAsync(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.Forbidden, $"Expected 403, got {(int)r.StatusCode}: {text}");
        return text;
    }

    [DbFact]
    public async Task Silver_shows_its_plan_and_refuses_a_third_login()
    {
        await lic.ExecAsync("UPDATE users SET is_active = false WHERE username <> 'admin'");
        var sum = await lic.InstallAsync(lic.Sign(LicenceTier.Silver));
        Assert.Equal("Silver", sum.Plan);
        Assert.Equal(2, sum.LoginsAllowed);
        Assert.Equal(1, sum.LoginsUsed);

        var second = "cashier" + Guid.NewGuid().ToString("N")[..6];
        var ok = await lic.NewUserAsync(second);
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());

        var third = "cashier" + Guid.NewGuid().ToString("N")[..6];
        Assert.Contains("Your Silver plan allows 2 logins. Call 94868 77453 to upgrade", await RefusedAsync(await lic.NewUserAsync(third)));

        // A third login made while on Gold can't sign in once the shop is back on Silver.
        await lic.InstallAsync(lic.Sign(LicenceTier.Gold));
        var made = await lic.NewUserAsync(third);
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());
        await lic.InstallAsync(lic.Sign(LicenceTier.Silver));
        Assert.Contains("allows 2 logins", await RefusedAsync(await lic.LoginResponseAsync(third, "Start@123")));
        Assert.True((await lic.LoginResponseAsync(second, "Start@123")).IsSuccessStatusCode);
    }

    [DbFact]
    public async Task A_device_over_the_plan_cannot_sign_in_until_another_signs_out()
    {
        await lic.ExecAsync("UPDATE users SET is_active = false WHERE username <> 'admin'");
        var free = lic.Licence.DevicesInUse;
        await lic.InstallAsync(lic.Sign(LicenceTier.Silver, limits: new LicenceLimits { Devices = free + 2 }));
        await lic.LoginAsync("admin", AdminPassword, device: "counter-1");
        var phone = await lic.LoginResponseAsync("admin", AdminPassword, device: "owner-phone");
        Assert.True(phone.IsSuccessStatusCode);

        Assert.Contains("signed in at a time", await RefusedAsync(await lic.LoginResponseAsync("admin", AdminPassword, device: "counter-2")));

        var refresh = (await phone.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("refreshToken").GetString();
        using (var c = lic.Client(device: "owner-phone"))
            Assert.True((await c.PostAsJsonAsync("auth/logout", new { refreshToken = refresh }, Json)).IsSuccessStatusCode);
        await lic.LoginAsync("admin", AdminPassword, device: "counter-2");
    }

    [DbFact]
    public async Task Gold_features_are_refused_on_silver_with_the_way_to_upgrade()
    {
        await lic.InstallAsync(lic.Sign(LicenceTier.Silver));
        Assert.Contains("needs the Gold plan", await RefusedAsync(await lic.Admin.GetAsync("reports/profit-loss")));
        Assert.Contains("94868 77453", await RefusedAsync(await lic.Admin.PostAsJsonAsync("pos/hold", new { }, Json)));
        var shop = await lic.IdAsync("SELECT id FROM locations WHERE code = 'SHOWROOM'");
        var po = Doc(DocType.PurchaseOrder, shop, null, LicensedApiFixture.Today);
        Assert.Contains("Purchase orders and goods receipts", await RefusedAsync(await lic.Admin.PostAsJsonAsync("docs", po, Json)));
        // Reading lists used by the bill screen still works; only changing them is refused.
        Assert.True((await lic.Admin.GetAsync("masters/agents")).IsSuccessStatusCode);
        await RefusedAsync(await lic.Admin.PostAsJsonAsync("masters/agents", new { code = "A1", name = "Agent" }, Json));

        await lic.InstallAsync(lic.Sign(LicenceTier.Gold));
        var pl = await lic.Admin.GetAsync("reports/profit-loss");
        Assert.True(pl.IsSuccessStatusCode, await pl.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task After_the_grace_period_data_stays_readable_but_nothing_can_be_saved()
    {
        var grace = await lic.InstallAsync(lic.Sign(LicenceTier.Gold, expires: LicensedApiFixture.Today.AddDays(-10)));
        Assert.Equal("Grace", grace.Status);
        Assert.False(grace.ReadOnly);
        Assert.Equal("error", grace.Banner!.Level);
        var during = await lic.Admin.PostAsJsonAsync("masters/categories", new { name = "Grace " + Guid.NewGuid().ToString("N")[..6], isActive = true }, Json);
        Assert.True(during.IsSuccessStatusCode, await during.Content.ReadAsStringAsync());

        var over = await lic.InstallAsync(lic.Sign(LicenceTier.Gold, expires: LicensedApiFixture.Today.AddDays(-40)));
        Assert.True(over.ReadOnly);
        Assert.True((await lic.Admin.GetAsync("masters/items")).IsSuccessStatusCode);
        Assert.True((await lic.Admin.GetAsync("reports/sales-register")).IsSuccessStatusCode);
        Assert.Contains("grace period is over", await RefusedAsync(
            await lic.Admin.PostAsJsonAsync("masters/categories", new { name = "Late " + Guid.NewGuid().ToString("N")[..6], isActive = true }, Json)));
        // Signing in still works, and so does adding the renewed licence.
        await lic.LoginAsync("admin", AdminPassword);
        var renewed = await lic.InstallAsync(lic.Sign(LicenceTier.Gold, expires: LicensedApiFixture.Today.AddYears(1)));
        Assert.False(renewed.ReadOnly);
    }

    [DbFact]
    public async Task A_licence_for_another_computer_or_a_changed_file_is_not_installed()
    {
        var wrong = await lic.Admin.PostAsJsonAsync("licence", new { text = lic.Sign(LicenceTier.Platinum, machine: "AAAA-BBBB-CCCC-DDDD") }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains(MachineCode.Current(), await wrong.Content.ReadAsStringAsync());

        var good = lic.Sign(LicenceTier.Platinum, machine: MachineCode.Current());
        var tampered = good.Replace("\"signature\": \"", "\"signature\": \"AB");
        Assert.Equal(HttpStatusCode.BadRequest, (await lic.Admin.PostAsJsonAsync("licence", new { text = tampered }, Json)).StatusCode);

        var sum = await lic.InstallAsync(good);
        Assert.Equal("Platinum", sum.Plan);
        Assert.Equal(MachineCode.Current(), sum.LicensedMachine);
    }
}
