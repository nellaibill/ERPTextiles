// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

namespace AllBiz.Licensing;

public sealed record LicenceFeatureView(string Key, string Name, string Plan, bool Enabled);
public sealed record LicenceBannerView(string Level, string Text);

/// <summary>What the Licence panel and the warning banner show. Sent as JSON by each app's licence endpoint.</summary>
public sealed record LicenceSummary(
    string Status,
    string Edition,
    string EditionName,
    string Plan,
    string? PlanKind,
    string? LicenceId,
    string? Customer,
    string? Shop,
    string? Town,
    DateOnly? Issued,
    DateOnly? Ends,
    DateOnly? GraceEnds,
    int? DaysLeft,
    DateOnly? SupportUntil,
    bool ReadOnly,
    string? ReadOnlyReason,
    int? LoginsAllowed,
    int? LoginsUsed,
    int? DevicesAllowed,
    int DevicesInUse,
    int? BranchesAllowed,
    int? BranchesUsed,
    string MachineCode,
    string? LicensedMachine,
    string SupportPhone,
    string? Problem,
    LicenceBannerView? Banner,
    string[] Features,
    LicenceFeatureView[] Catalogue,
    int? StaffAllowed,
    int? StaffUsed)
{
    public static LicenceSummary From(LicenceService service, int? loginsUsed = null, int? branchesUsed = null, int? staffUsed = null)
    {
        var s = service.Current;
        var l = s.Licence;
        return new LicenceSummary(
            s.Status.ToString(), s.Edition, Editions.Name(s.Edition), s.PlanName, l?.Plan, l?.Id, l?.Customer, l?.Shop, l?.Town,
            l?.Issued, s.Ends, s.GraceEnds, s.DaysLeft, l?.SupportUntil, s.ReadOnly, s.ReadOnlyReason,
            s.Limits.Logins, loginsUsed, s.Limits.Devices, service.DevicesInUse, s.Limits.Branches, branchesUsed,
            s.MachineCode, l?.Machine, s.SupportPhone, s.Problem,
            s.Banner is null ? null : new LicenceBannerView(s.Banner.Level, s.Banner.Text),
            s.EnabledFeatures.ToArray(),
            LicencePlans.Features(s.Edition).Select(f => new LicenceFeatureView(f.Key, f.Name, LicencePlans.TierName(s.Edition, f.MinTier), s.Has(f.Key))).ToArray(),
            s.Limits.Staff, staffUsed);
    }
}
