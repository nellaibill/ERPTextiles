using AllBiz.Licensing;
using AllBiz.Licensing.Web;
using K = AllBiz.Licensing.LicencePlans.Keys;

namespace TextileErp.Api.Infrastructure.Licensing;

/// <summary>The textile shop's licence: Silver / Gold / Platinum from the pricing plan, section 4.</summary>
public static class TextileLicensing
{
    /// <summary>
    /// The licence file lives in App_Data (Licence:Folder to move it). Development installs and demo installs
    /// (Seed:DemoData) run without one, with everything on, so the local demos need nothing.
    /// </summary>
    public static IServiceCollection AddLicensing(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var folder = config["Licence:Folder"] is { Length: > 0 } f
            ? Path.GetFullPath(f, env.ContentRootPath)
            : Path.Combine(env.ContentRootPath, "App_Data");
        services.AddSingleton(new LicenceOptions
        {
            Edition = Editions.Textile,
            Folder = folder,
            DevelopmentMode = env.IsDevelopment() || config.GetValue("Seed:DemoData", false),
        });
        services.AddSingleton(LicenceTrust.Production);
        services.AddSingleton(sp => new LicenceService(sp.GetRequiredService<LicenceOptions>(), sp.GetRequiredService<LicenceTrust>()));
        services.AddSingleton(Routes);
        return services;
    }

    /// <summary>
    /// Screens whose whole route needs a plan. Lists other screens also read (agents, price lists, the chart of accounts)
    /// are gated only for changes, so a Silver shop's bill screen still loads. Document types (purchase orders, goods
    /// receipts, sales orders, delivery challans), lot tracking, godowns and loyalty are checked in the services.
    /// </summary>
    public static readonly LicenceRouteTable Routes = new()
    {
        AlwaysAllowed = ["/api/v1/auth", "/api/v1/licence", "/api/health"],
        Routes =
        [
            new("/api/v1/accounts/tally-export", K.TallyExport),
            new("/api/v1/accounts/vouchers", K.Accounts),
            new("/api/v1/accounts/ledgers", K.Accounts, writesOnly: true),
            new("/api/v1/accounts/bank-reco", K.Accounts),
            new("/api/v1/accounts/fixed-assets", K.Accounts),
            new("/api/v1/accounts/tds-sections", K.Accounts),
            new("/api/v1/reports/trial-balance", K.Accounts),
            new("/api/v1/reports/profit-loss", K.Accounts),
            new("/api/v1/reports/balance-sheet", K.Accounts),
            new("/api/v1/reports/day-book", K.Accounts),
            new("/api/v1/reports/tds", K.Accounts),
            new("/api/v1/reports/stock-aging", K.StockAgeing),
            new("/api/v1/reports/salesman-performance", K.SalesmanIncentive),
            new("/api/v1/reports/agent-commission", K.Agents),
            new("/api/v1/reports/bill-profit", K.BillProfit),
            new("/api/v1/docs/profit", K.BillProfit),
            new("/api/v1/docs/*/eway-bill", K.EwayBill),
            new("/api/v1/admin/books-lock", K.MonthLock, writesOnly: true),
            new("/api/v1/pos/hold", K.HoldBills),
            new("/api/v1/masters/agents", K.Agents, writesOnly: true),
            new("/api/v1/masters/price-lists", K.Wholesale, writesOnly: true),
        ],
    };
}
