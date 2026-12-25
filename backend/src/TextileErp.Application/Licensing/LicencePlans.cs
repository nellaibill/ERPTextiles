// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

namespace AllBiz.Licensing;

/// <summary>A feature that needs at least a given plan.</summary>
public sealed record LicenceFeature(string Key, string Name, LicenceTier MinTier);

/// <summary>
/// Silver / Gold / Platinum per edition, from D:\ERP\docs\AllBizERP-pricing-plan.md sections 4, 5 and 6. Features not
/// listed here are in every plan. The limits here are the defaults the licence tool writes; the licence file's own
/// limits are what the app enforces (so an extra login bought on top of Silver is just a bigger number in the file).
/// </summary>
public static class LicencePlans
{
    public static class Keys
    {
        // Textile and mobile shops
        public const string Accounts = "accounts";
        public const string TallyExport = "tally-export";
        public const string EwayBill = "eway-bill";
        public const string MonthLock = "month-lock";
        public const string BillProfit = "bill-profit";
        public const string HoldBills = "hold-bills";
        public const string Loyalty = "loyalty";
        public const string StockAgeing = "stock-ageing";
        // Textile
        public const string Godowns = "godowns";
        public const string PurchaseOrders = "purchase-orders";
        public const string RollsLots = "rolls-lots";
        public const string Agents = "agents";
        public const string SalesmanIncentive = "salesman-incentive";
        public const string Wholesale = "wholesale";
        // Mobile shop
        public const string Repairs = "repairs";
        public const string Buyback = "buyback";
        public const string Financier = "financier";
        public const string StockTransfers = "stock-transfers";
        // Restaurant
        public const string WaiterScreen = "waiter-screen";
        public const string KitchenDisplay = "kitchen-display";
        public const string Coupons = "coupons";
        public const string ActivityLog = "activity-log";
        public const string OnlineOrders = "online-orders";
        public const string Catering = "catering";
        // AllBiz Staff
        public const string Payroll = "payroll";
    }

    private static readonly LicenceFeature[] TextileFeatures =
    [
        new(Keys.HoldBills, "Hold and recall bills", LicenceTier.Gold),
        new(Keys.BillProfit, "Profit per bill", LicenceTier.Gold),
        new(Keys.Godowns, "Godown stock (more than one stock place)", LicenceTier.Gold),
        new(Keys.StockAgeing, "Stock ageing", LicenceTier.Gold),
        new(Keys.PurchaseOrders, "Purchase orders and goods receipts", LicenceTier.Gold),
        new(Keys.Loyalty, "Loyalty points", LicenceTier.Gold),
        new(Keys.Accounts, "Full accounts (vouchers, ledgers, profit and loss, balance sheet, bank reconciliation, TDS, fixed assets)", LicenceTier.Gold),
        new(Keys.MonthLock, "Month lock", LicenceTier.Gold),
        new(Keys.TallyExport, "Tally export", LicenceTier.Gold),
        new(Keys.EwayBill, "E-way bills", LicenceTier.Gold),
        new(Keys.RollsLots, "Rolls and lots", LicenceTier.Gold),
        new(Keys.Agents, "Agents and commission", LicenceTier.Gold),
        new(Keys.SalesmanIncentive, "Salesman incentive", LicenceTier.Gold),
        new(Keys.Wholesale, "Wholesale (price lists, sales orders, delivery challans)", LicenceTier.Gold),
    ];

    private static readonly LicenceFeature[] MobileFeatures =
    [
        new(Keys.StockAgeing, "Stock ageing", LicenceTier.Gold),
        new(Keys.Loyalty, "Loyalty points", LicenceTier.Gold),
        new(Keys.Accounts, "Full accounts (profit and loss, balance sheet, day book, bank reconciliation, TDS, fixed assets)", LicenceTier.Gold),
        new(Keys.MonthLock, "Month lock", LicenceTier.Gold),
        new(Keys.TallyExport, "Tally export", LicenceTier.Gold),
        new(Keys.EwayBill, "E-way bills", LicenceTier.Gold),
        new(Keys.Repairs, "Repairs and job cards", LicenceTier.Gold),
        new(Keys.Buyback, "Used-phone buyback", LicenceTier.Gold),
        new(Keys.Financier, "Financier on the bill", LicenceTier.Gold),
        new(Keys.StockTransfers, "Stock transfers between branches", LicenceTier.Platinum),
    ];

    private static readonly LicenceFeature[] RestaurantFeatures =
    [
        new(Keys.WaiterScreen, "Waiter screen on phones and tablets", LicenceTier.Gold),
        new(Keys.KitchenDisplay, "Kitchen display", LicenceTier.Gold),
        new(Keys.Coupons, "Coupons", LicenceTier.Gold),
        new(Keys.ActivityLog, "Activity log", LicenceTier.Gold),
        new(Keys.OnlineOrders, "Own ordering website, online payment and delivery", LicenceTier.Platinum),
        new(Keys.Catering, "Catering packages and enquiries", LicenceTier.Platinum),
    ];

    /// <summary>Attendance (machine link, shifts, rules, live board, register) is in every AllBiz Staff plan.</summary>
    private static readonly LicenceFeature[] StaffFeatures =
    [
        new(Keys.Payroll, "Payroll (salaries, PF / ESI, advances, payslips)", LicenceTier.Gold),
    ];

    public static IReadOnlyList<LicenceFeature> Features(string edition) => edition switch
    {
        Editions.Textile => TextileFeatures,
        Editions.Mobile => MobileFeatures,
        Editions.Restaurant => RestaurantFeatures,
        Editions.Staff => StaffFeatures,
        _ => [],
    };

    public static LicenceFeature? Feature(string edition, string key) => Features(edition).FirstOrDefault(f => f.Key == key);

    /// <summary>
    /// The plan's name as the price list says it. AllBiz Staff sells "Attendance" (Silver) and "Attendance + payroll"
    /// (Gold); Platinum is the quoted plan for more than 50 staff. The shops' plans are Silver, Gold and Platinum.
    /// </summary>
    public static string TierName(string edition, LicenceTier tier) => (edition, tier) switch
    {
        (Editions.Staff, LicenceTier.Silver) => "Attendance",
        (Editions.Staff, LicenceTier.Gold) => "Attendance + payroll",
        (Editions.Staff, LicenceTier.Platinum) => "Attendance + payroll (over 50 staff)",
        _ => tier.ToString(),
    };

    /// <summary>
    /// Default limits per plan. Textile and mobile: Silver is 1 counter + the owner's phone and 2 logins; Gold is up to
    /// 3 counters (+ the owner's phone) and 6 logins; Platinum has no limits on the shop network. Restaurant: Silver is
    /// the billing PC + 2 devices and 3 logins; Gold up to 10 devices; Platinum no limits.
    /// </summary>
    public static LicenceLimits DefaultLimits(string edition, LicenceTier tier) => (edition, tier) switch
    {
        (Editions.Restaurant, LicenceTier.Silver) => new() { Companies = 1, Branches = 1, Logins = 3, Devices = 3 },
        (Editions.Restaurant, LicenceTier.Gold) => new() { Companies = 1, Branches = 1, Devices = 10 },
        (Editions.Restaurant, _) => new() { Companies = 1, Branches = 1 },
        // AllBiz Staff (section 6). A Gold shop's free attendance is the Silver plan issued with 15 staff.
        (Editions.Staff, LicenceTier.Silver) => new() { Staff = 25 },
        (Editions.Staff, LicenceTier.Gold) => new() { Staff = 50 },
        (Editions.Staff, _) => new(),
        (_, LicenceTier.Silver) => new() { Companies = 1, Branches = 1, Logins = 2, Devices = 2 },
        (_, LicenceTier.Gold) => new() { Companies = 1, Branches = 1, Logins = 6, Devices = 4 },
        _ => new() { Companies = 1 },
    };
}
