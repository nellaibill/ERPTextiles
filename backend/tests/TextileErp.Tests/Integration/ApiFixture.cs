using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using TextileErp.Application.Trade;

namespace TextileErp.Tests.Integration;

/// <summary>
/// Runs the real API in memory against a fresh PostgreSQL database, created for the run and dropped afterwards.
/// Set TEXTILE_ERP_TEST_DB to a server connection string without a database, for example
/// "Host=localhost;Port=5432;Username=postgres;Password=...". Without it, these tests are skipped.
/// The login must be allowed to create databases. Never point it at a production server.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public static readonly string? Server = Environment.GetEnvironmentVariable("TEXTILE_ERP_TEST_DB");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    /// <summary>The admin's own password, set at the start of the run in place of the starting one.</summary>
    public const string AdminPassword = "Admin@2026";

    private readonly string database = $"textile_erp_test_{Guid.NewGuid():N}"[..32];
    private WebApplicationFactory<Program>? factory;
    public HttpClient Client { get; private set; } = null!;
    public string ConnectionString { get; private set; } = "";
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.Today);

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Server)) return;
        ConnectionString = $"{Server};Database={database}";
        // Read by Program's builder before the test host can override settings; the app creates and migrates the database.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Seed__DemoData", "false");
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Development"));
        Client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/api/v1/") });

        // A fresh install's admin can do nothing but change the starting password, as the owner does at first sign-in.
        using (var first = NewClient(await LoginAsync("admin", "Admin@123")))
            await EnsureOk(await first.PostAsJsonAsync("auth/change-password",
                new { currentPassword = "Admin@123", newPassword = AdminPassword }, Json));
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await LoginAsync("admin", AdminPassword));

        // First-run setup, as the owner does it: invoices cannot be posted until the company's state is known.
        var company = await GetAsync<CompanyDto>("admin/company");
        var r = await Client.PutAsJsonAsync("admin/company", company with { Name = "Test Textiles", Gstin = "33ABCDE1234F1Z7", StateCode = "33" }, Json);
        await EnsureOk(r);
    }

    public async Task DisposeAsync()
    {
        if (factory is null) return;
        Client.Dispose();
        await factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection($"{Server};Database=postgres");
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", c);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>The running app's services, for calling an application service directly.</summary>
    public IServiceScope Scope() => factory!.Services.CreateScope();

    public HttpClient NewClient(string? token = null)
    {
        var c = factory!.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/api/v1/") });
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public async Task<string> LoginAsync(string user, string password)
    {
        using var c = NewClient();
        var r = await c.PostAsJsonAsync("auth/login", new { username = user, password }, Json);
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("accessToken").GetString()!;
    }

    // ------------------------------------------------------------ HTTP helpers

    public async Task<T> GetAsync<T>(string url, HttpClient? client = null)
    {
        var r = await (client ?? Client).GetAsync(url);
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task<T> PostAsync<T>(string url, object? body = null, HttpClient? client = null)
    {
        var r = await (client ?? Client).PostAsJsonAsync(url, body, Json);
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>Posts and expects a 4xx refusal; returns the problem text for asserting on.</summary>
    public async Task<string> PostRefusedAsync(string url, object? body = null, HttpClient? client = null)
    {
        var r = await (client ?? Client).PostAsJsonAsync(url, body, Json);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True((int)r.StatusCode is >= 400 and < 500, $"Expected a refusal from {url}, got {(int)r.StatusCode}: {text}");
        return text;
    }

    private static async Task EnsureOk(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode)
            throw new Xunit.Sdk.XunitException($"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri} -> {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
    }

    // ------------------------------------------------------------ database helpers

    public async Task<T> ScalarAsync<T>(string sql, params object[] args)
    {
        await using var c = new NpgsqlConnection(ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        var v = await cmd.ExecuteScalarAsync();
        return v is null or DBNull ? default! : (T)Convert.ChangeType(v, typeof(T));
    }

    public Task<long> IdAsync(string table, string column, string value) =>
        ScalarAsync<long>($"SELECT id FROM {table} WHERE {column} = $1", value);

    public Task<decimal> StockAsync(long variantId) =>
        ScalarAsync<decimal>("SELECT COALESCE(SUM(quantity), 0) FROM stock_balances WHERE variant_id = $1", variantId);

    /// <summary>Debits minus credits of every ledger entry a document made (zero when balanced).</summary>
    public Task<decimal> LedgerDifferenceAsync(TradeDocumentDto doc) =>
        ScalarAsync<decimal>("SELECT COALESCE(SUM(debit - credit), 0) FROM ledger_entries WHERE source_type = $1 AND source_id = $2", doc.Type.ToString(), doc.Id);

    public Task<int> LedgerLinesAsync(TradeDocumentDto doc) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM ledger_entries WHERE source_type = $1 AND source_id = $2", doc.Type.ToString(), doc.Id);

    /// <summary>Balance of one account for one document's entries (debit positive).</summary>
    public Task<decimal> AccountAmountAsync(TradeDocumentDto doc, string accountCode) =>
        ScalarAsync<decimal>("""
            SELECT COALESCE(SUM(e.debit - e.credit), 0) FROM ledger_entries e JOIN ledger_accounts a ON a.id = e.account_id
            WHERE e.source_type = $1 AND e.source_id = $2 AND a.code = $3
            """, doc.Type.ToString(), doc.Id, accountCode);

    // ------------------------------------------------------------ test data

    private int seq;
    public string Unique(string prefix) => $"{prefix}{Interlocked.Increment(ref seq):000}{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";

    public async Task<ItemDto> CreateItemAsync(string taxGroup, decimal purchase, decimal sale, ItemKind kind = ItemKind.Piece, string uom = "PCS")
    {
        var dto = new ItemDto(0, null, Unique("Test item "), null, await IdAsync("categories", "name", "Others"), null, null, null, null, "6211",
            await IdAsync("uoms", "code", uom), null, await IdAsync("tax_groups", "name", taxGroup), null, kind, kind == ItemKind.Fabric, 0, true,
            [new VariantDto(0, null, null, null, null, sale, sale, sale, purchase, true)], 0);
        return await PostAsync<ItemDto>("masters/items", dto);
    }

    public async Task<PartyDto> CreatePartyAsync(PartyType type, string state, decimal creditLimit = 0) =>
        await PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, Unique("Party "), type, null, null, state, null, null, null, null, null, null,
            creditLimit, 30, null, null, null, 0, true, 0));

    public Task<long> ShowroomAsync() => IdAsync("locations", "code", "SHOWROOM");

    public static TradeLineDto Line(long variantId, decimal qty, decimal rate) =>
        new(0, variantId, null, null, null, null, false, null, null, null, null, null, qty, rate, 0, 0, 0, 0, 0, 0, 0, 0, null, null, null, null);

    public static TradeDocumentDto Doc(DocType type, long locationId, long? partyId, DateOnly date, params TradeLineDto[] lines) =>
        new(0, type, SalesChannel.Wholesale, null, date, locationId, null, partyId, null, null, null, null, null, false, DocStatus.Draft,
            type is DocType.PurchaseInvoice ? "BILL-" + Guid.NewGuid().ToString("N")[..6] : null, type is DocType.PurchaseInvoice ? date : null, null,
            false, null, 0, null, null, null, null, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, 0, 0, null, null, lines.ToList(), [], 0);

    /// <summary>Saves a draft and posts it.</summary>
    public async Task<TradeDocumentDto> PostDocAsync(TradeDocumentDto doc, HttpClient? client = null)
    {
        var saved = await PostAsync<TradeDocumentDto>("docs", doc, client);
        return await PostAsync<TradeDocumentDto>($"docs/{saved.Id}/post", null, client);
    }
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFixture>;

/// <summary>A test that needs PostgreSQL: skipped unless TEXTILE_ERP_TEST_DB is set.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (string.IsNullOrEmpty(ApiFixture.Server)) Skip = "Set TEXTILE_ERP_TEST_DB to run the database tests (see ApiFixture).";
    }
}
