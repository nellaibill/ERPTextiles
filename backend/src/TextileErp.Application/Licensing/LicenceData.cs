// AllBizERP licence core. The same files are copied into each app (ERPTextiles, ERPMobileShop, ERPRestaurant, AllBizStaff) and the
// licence tool (D:\ERP\tools\licence). Keep the copies identical: change them here first, then copy.

using System.Text.Json.Serialization;

namespace AllBiz.Licensing;

/// <summary>The editions a licence can be for. Platform editions join this list later.</summary>
public static class Editions
{
    public const string Textile = "textile";
    public const string Mobile = "mobile";
    public const string Restaurant = "restaurant";
    /// <summary>AllBiz Staff (attendance and payroll), sold on its own or with a Gold / Platinum shop.</summary>
    public const string Staff = "staff";

    public static readonly string[] All = [Textile, Mobile, Restaurant, Staff];

    public static string Name(string edition) => edition switch
    {
        Textile => "Textile shop",
        Mobile => "Mobile shop",
        Restaurant => "Restaurant",
        Staff => "AllBiz Staff",
        _ => edition,
    };
}

public enum LicenceTier { Silver = 1, Gold = 2, Platinum = 3 }

public static class LicencePlanKinds
{
    /// <summary>Bought once; works for ever. The yearly fee (AMC) only buys support and updates.</summary>
    public const string OneTime = "one-time";
    /// <summary>Paid every year; stops at the end date (after a grace period).</summary>
    public const string Yearly = "yearly";
}

/// <summary>What the customer may use at once. A missing (null) limit means no limit.</summary>
public sealed record LicenceLimits
{
    public int? Companies { get; init; }
    public int? Branches { get; init; }
    /// <summary>Active user accounts (named logins).</summary>
    public int? Logins { get; init; }
    /// <summary>Counters, phones and tablets signed in at the same time.</summary>
    public int? Devices { get; init; }
    /// <summary>AllBiz Staff: employees marked as working (people who have left don't count).</summary>
    public int? Staff { get; init; }
}

/// <summary>
/// What one installation is licensed for: the platform plan's "licence file per installation" (section 3.5).
/// Prices stay out of it; it records what the customer ordered.
/// </summary>
public sealed record LicenceData
{
    public int Format { get; init; } = 1;
    /// <summary>Our own reference, e.g. ABT-2026-0001.</summary>
    public string Id { get; init; } = "";
    public string Customer { get; init; } = "";
    public string? Shop { get; init; }
    public string? Town { get; init; }
    public string? Phone { get; init; }
    public string Edition { get; init; } = "";
    public LicenceTier Tier { get; init; }
    /// <summary><see cref="LicencePlanKinds.OneTime"/> or <see cref="LicencePlanKinds.Yearly"/>.</summary>
    public string Plan { get; init; } = LicencePlanKinds.OneTime;
    /// <summary>Extra modules ordered on top of the edition (platform add-ons later, e.g. staff-attendance).</summary>
    public string[] Addons { get; init; } = [];
    public LicenceLimits Limits { get; init; } = new();
    public DateOnly Issued { get; init; }
    /// <summary>Last day the software works normally. Null: never ends (one-time licence).</summary>
    public DateOnly? Expires { get; init; }
    /// <summary>Support and updates (AMC) paid up to this day. Shown only; nothing stops when it passes.</summary>
    public DateOnly? SupportUntil { get; init; }
    /// <summary>Days after <see cref="Expires"/> during which everything still works, with a warning.</summary>
    public int GraceDays { get; init; } = 30;
    /// <summary>The machine code of the one computer this licence runs on, or "*" for any computer.</summary>
    public string Machine { get; init; } = "";
    /// <summary>Phone number shown in refusals and warnings; the default is ours.</summary>
    public string? SupportPhone { get; init; }

    [JsonIgnore] public bool IsYearly => Plan == LicencePlanKinds.Yearly;
}
