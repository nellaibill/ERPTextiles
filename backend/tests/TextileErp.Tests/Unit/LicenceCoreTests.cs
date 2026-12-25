using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllBiz.Licensing;
using K = AllBiz.Licensing.LicencePlans.Keys;

namespace TextileErp.Tests.Unit;

/// <summary>
/// The licence core shared by the shop apps and AllBiz Staff: signature checking, plan gates, limits, expiry and the trial.
/// (The same tests run in ERPMobileShop and ERPRestaurant against their copies of the core.)
/// </summary>
public class LicenceCoreTests : IDisposable
{
    private const string Edition = Editions.Textile;
    private const string ThisMachine = "1111-2222-3333-4444";
    private static readonly DateOnly Today = new(2027, 3, 15);

    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly LicenceTrust trust;
    private readonly string folder = Path.Combine(Path.GetTempPath(), "licence-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTime time = new(Today);

    public LicenceCoreTests() => trust = new LicenceTrust("test", key.ExportSubjectPublicKeyInfoPem());

    public void Dispose()
    {
        key.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private static LicenceData Licence(LicenceTier tier = LicenceTier.Silver, DateOnly? expires = null, string machine = ThisMachine,
        string edition = Edition, int graceDays = 30) => new()
    {
        Id = "TEST-0001",
        Customer = "Test Shop",
        Edition = edition,
        Tier = tier,
        Plan = expires is null ? LicencePlanKinds.OneTime : LicencePlanKinds.Yearly,
        Limits = LicencePlans.DefaultLimits(edition, tier),
        Issued = Today.AddDays(-400),
        Expires = expires,
        GraceDays = graceDays,
        Machine = machine,
    };

    private string Sign(LicenceData l) => LicenceFile.Create(l, key, "test");

    private LicenceService Service(bool development = false, string machine = ThisMachine) =>
        new(new LicenceOptions { Edition = Edition, Folder = folder, DevelopmentMode = development }, trust, time, () => machine);

    private static LicenceState Evaluate(LicenceData? l, DateOnly? today = null, bool development = false, DateOnly? trialStarted = null,
        DateOnly? wrongMachineSince = null, string machine = ThisMachine) =>
        LicenceEvaluator.Evaluate(l, new LicenceContext
        {
            Edition = Edition,
            DevelopmentMode = development,
            Today = today ?? Today,
            MachineCode = machine,
            TrialStarted = trialStarted ?? Today,
            WrongMachineSince = wrongMachineSince,
        });

    // ------------------------------------------------------------------ signature

    [Fact]
    public void A_signed_licence_reads_back_exactly()
    {
        var l = Licence(LicenceTier.Gold, expires: Today.AddYears(1)) with { Shop = "Main road", Addons = ["staff-attendance"] };
        var back = LicenceFile.Read(Sign(l), trust);
        Assert.Equal(l.Id, back.Id);
        Assert.Equal(LicenceTier.Gold, back.Tier);
        Assert.Equal(l.Expires, back.Expires);
        Assert.Equal(l.Limits, back.Limits);
        Assert.Equal(["staff-attendance"], back.Addons);
    }

    [Fact]
    public void A_changed_licence_is_refused()
    {
        var text = Sign(Licence());
        var env = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text)!;
        var payload = env["payload"].GetString()!;
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload.Replace('-', '+').Replace('_', '/').PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=')));
        var platinum = json.Replace("\"silver\"", "\"platinum\"");
        Assert.NotEqual(json, platinum);
        var forged = text.Replace(payload, Convert.ToBase64String(Encoding.UTF8.GetBytes(platinum)).TrimEnd('=').Replace('+', '-').Replace('/', '_'));

        var e = Assert.Throws<LicenceFileException>(() => LicenceFile.Read(forged, trust));
        Assert.Contains("changed", e.Message);
    }

    [Fact]
    public void A_licence_signed_with_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var text = LicenceFile.Create(Licence(), other, "test"); // claims our key id, signed with someone else's key
        Assert.Throws<LicenceFileException>(() => LicenceFile.Read(text, trust));
        // ...and the production key doesn't accept a test key's licence either.
        Assert.Throws<LicenceFileException>(() => LicenceFile.Read(Sign(Licence()), LicenceTrust.Production));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{\"kind\":\"allbiz-licence\",\"version\":1,\"keyId\":\"test\",\"payload\":\"%%%\",\"signature\":\"abc\"}")]
    public void Rubbish_is_not_a_licence(string text) => Assert.Throws<LicenceFileException>(() => LicenceFile.Read(text, trust));

    [Fact]
    public void The_production_key_loads() => Assert.True(LicenceTrust.Production.Knows(LicenceKeys.ProductionKeyId));

    [Fact]
    public void Machine_codes_compare_without_dashes_or_case()
    {
        var code = MachineCode.FromRaw("4c4c4544-0042-3510-8051-b4c04f4d4e31");
        Assert.Matches("^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$", code);
        Assert.True(MachineCode.Matches(code.ToLowerInvariant().Replace("-", ""), code));
        Assert.True(MachineCode.Matches(MachineCode.AnyMachine, code));
        Assert.False(MachineCode.Matches(ThisMachine, code));
        Assert.Matches("^[0-9A-F]{4}-", MachineCode.Current());
    }

    // ------------------------------------------------------------------ plans

    [Fact]
    public void Silver_has_the_counter_but_not_gold_features()
    {
        var s = Evaluate(Licence(LicenceTier.Silver));
        Assert.Equal(LicenceStatus.Active, s.Status);
        Assert.False(s.ReadOnly);
        Assert.Null(s.Banner);
        foreach (var f in LicencePlans.Features(Edition)) Assert.False(s.Has(f.Key), f.Key);
        Assert.True(s.Has("billing")); // anything not listed is in every plan
        Assert.Contains("Gold plan", LicenceText.FeatureRefused(s, LicencePlans.Features(Edition)[0].Key));
    }

    [Fact]
    public void Gold_and_platinum_get_their_features()
    {
        var gold = Evaluate(Licence(LicenceTier.Gold));
        var platinum = Evaluate(Licence(LicenceTier.Platinum));
        foreach (var f in LicencePlans.Features(Edition))
        {
            Assert.Equal(f.MinTier <= LicenceTier.Gold, gold.Has(f.Key));
            Assert.True(platinum.Has(f.Key), f.Key);
        }
    }

    [Fact]
    public void Default_limits_follow_the_pricing_plan()
    {
        Assert.Equal(new LicenceLimits { Companies = 1, Branches = 1, Logins = 2, Devices = 2 }, LicencePlans.DefaultLimits(Editions.Textile, LicenceTier.Silver));
        Assert.Equal(6, LicencePlans.DefaultLimits(Editions.Mobile, LicenceTier.Gold).Logins);
        Assert.Null(LicencePlans.DefaultLimits(Editions.Mobile, LicenceTier.Platinum).Branches);
        Assert.Equal(3, LicencePlans.DefaultLimits(Editions.Restaurant, LicenceTier.Silver).Logins);
        Assert.Equal(10, LicencePlans.DefaultLimits(Editions.Restaurant, LicenceTier.Gold).Devices);
        Assert.Equal(25, LicencePlans.DefaultLimits(Editions.Staff, LicenceTier.Silver).Staff);
        Assert.Equal(50, LicencePlans.DefaultLimits(Editions.Staff, LicenceTier.Gold).Staff);
        Assert.Equal("Attendance + payroll", LicencePlans.TierName(Editions.Staff, LicenceTier.Gold));
        Assert.Equal("Gold", LicencePlans.TierName(Edition, LicenceTier.Gold));
    }

    // ------------------------------------------------------------------ development, trial, expiry, machine

    [Fact]
    public void Development_installs_need_no_licence()
    {
        var s = Evaluate(null, development: true, trialStarted: Today.AddYears(-2));
        Assert.Equal(LicenceStatus.Development, s.Status);
        Assert.True(s.AllFeatures);
        Assert.False(s.ReadOnly);
        Assert.Null(s.Banner);
        Assert.Null(s.Limits.Logins);
    }

    [Fact]
    public void A_real_install_without_a_licence_gets_a_trial_then_turns_read_only()
    {
        var trial = Evaluate(null, trialStarted: Today.AddDays(-10));
        Assert.Equal(LicenceStatus.Trial, trial.Status);
        Assert.True(trial.Has(LicencePlans.Features(Edition)[0].Key));
        Assert.Equal(20, trial.DaysLeft);
        Assert.Equal(LicenceBanner.Warning, trial.Banner!.Level);
        Assert.Contains(ThisMachine, trial.Banner.Text);

        var over = Evaluate(null, trialStarted: Today.AddDays(-31));
        Assert.Equal(LicenceStatus.TrialOver, over.Status);
        Assert.True(over.ReadOnly);
        Assert.Contains("You can still open your bills", over.ReadOnlyReason);
    }

    [Fact]
    public void A_yearly_plan_warns_then_has_a_grace_period_then_turns_read_only()
    {
        var ends = Today;
        Assert.Equal(LicenceStatus.Active, Evaluate(Licence(expires: ends), today: ends.AddDays(-45)).Status);

        var expiring = Evaluate(Licence(expires: ends), today: ends.AddDays(-5));
        Assert.Equal(LicenceStatus.Expiring, expiring.Status);
        Assert.Equal(5, expiring.DaysLeft);
        Assert.Contains("ends on", expiring.Banner!.Text);

        var grace = Evaluate(Licence(expires: ends), today: ends.AddDays(10));
        Assert.Equal(LicenceStatus.Grace, grace.Status);
        Assert.False(grace.ReadOnly);
        Assert.Equal(20, grace.DaysLeft);
        Assert.Equal(LicenceBanner.Error, grace.Banner!.Level);

        var expired = Evaluate(Licence(expires: ends), today: ends.AddDays(31));
        Assert.Equal(LicenceStatus.Expired, expired.Status);
        Assert.True(expired.ReadOnly);
        Assert.Equal(LicenceTier.Silver, expired.Tier); // still the shop's plan for reading its data
        Assert.Contains("94868 77453", expired.ReadOnlyReason);
    }

    [Fact]
    public void A_one_time_licence_never_ends() =>
        Assert.Equal(LicenceStatus.Active, Evaluate(Licence(), today: Today.AddYears(20)).Status);

    [Fact]
    public void Turning_the_clock_back_before_the_issue_date_does_not_help()
    {
        var l = Licence(expires: Today) with { Issued = Today.AddDays(-300), GraceDays = 0 };
        Assert.Equal(LicenceStatus.Expired, Evaluate(l with { Issued = Today.AddDays(1) }, today: Today.AddDays(-200)).Status);
    }

    [Fact]
    public void On_another_computer_it_works_for_a_while_then_turns_read_only()
    {
        var l = Licence(machine: "AAAA-BBBB-CCCC-DDDD");
        var soon = Evaluate(l, wrongMachineSince: Today.AddDays(-3));
        Assert.Equal(LicenceStatus.WrongMachine, soon.Status);
        Assert.False(soon.ReadOnly);
        Assert.Contains(ThisMachine, soon.Banner!.Text);

        var later = Evaluate(l, wrongMachineSince: Today.AddDays(-16));
        Assert.Equal(LicenceStatus.WrongMachineOver, later.Status);
        Assert.True(later.ReadOnly);

        Assert.Equal(LicenceStatus.Active, Evaluate(Licence(machine: MachineCode.AnyMachine)).Status);
    }

    [Fact]
    public void A_licence_for_another_edition_counts_as_no_licence()
    {
        var other = Edition == Editions.Mobile ? Editions.Textile : Editions.Mobile;
        var s = Evaluate(Licence(edition: other), trialStarted: Today.AddDays(-5));
        Assert.Equal(LicenceStatus.Trial, s.Status);
        Assert.Contains("edition", s.Problem);
    }

    // ------------------------------------------------------------------ the service: install, limits, state

    [Fact]
    public void Installing_checks_signature_edition_and_computer()
    {
        var svc = Service();
        Assert.Throws<LicenceFileException>(() => svc.Install("not a licence"));
        Assert.Contains("another computer", Assert.Throws<LicenceFileException>(() => svc.Install(Sign(Licence(machine: "AAAA-BBBB-CCCC-DDDD")))).Message);
        var other = Edition == Editions.Mobile ? Editions.Textile : Editions.Mobile;
        Assert.Contains("edition", Assert.Throws<LicenceFileException>(() => svc.Install(Sign(Licence(edition: other)))).Message);
        Assert.False(File.Exists(svc.LicencePath));

        var s = svc.Install(Sign(Licence(LicenceTier.Gold)));
        Assert.Equal(LicenceTier.Gold, s.Tier);
        Assert.True(File.Exists(svc.LicencePath));
        Assert.Equal(LicenceTier.Gold, Service().Current.Tier); // a restart reads the same file
    }

    [Fact]
    public void Silver_refuses_a_login_over_the_plan()
    {
        var max = LicencePlans.DefaultLimits(Edition, LicenceTier.Silver).Logins!.Value; // 2 in the shops, 3 in the restaurant
        var svc = Service();
        svc.Install(Sign(Licence(LicenceTier.Silver)));
        for (var used = 0; used < max; used++) svc.RequireRoomForLogin(used);
        var e = Assert.Throws<LicenceRefusedException>(() => svc.RequireRoomForLogin(max));
        Assert.StartsWith($"Your Silver plan allows {max} logins. Call 94868 77453 to upgrade", e.Message);

        // More logins left over from before the licence: the oldest ones (the owner's first) sign in, the next does not.
        var users = Enumerable.Range(1, max + 1).Select(i => (i * 7).ToString()).ToArray();
        foreach (var u in users[..max]) svc.RequireLoginAllowed(u, users);
        Assert.Throws<LicenceRefusedException>(() => svc.RequireLoginAllowed(users[max], users));
    }

    [Fact]
    public void Devices_are_counted_while_in_use()
    {
        var max = LicencePlans.DefaultLimits(Edition, LicenceTier.Silver).Devices!.Value;
        var svc = Service();
        svc.Install(Sign(Licence(LicenceTier.Silver)));
        svc.RequireDeviceAllowed("counter", "1");
        svc.RequireDeviceAllowed("phone", "1");
        for (var i = 3; i <= max; i++) svc.RequireDeviceAllowed("till-" + i, "1");
        svc.RequireDeviceAllowed("counter", "2"); // the same device again is fine
        Assert.Contains($"{max} devices", Assert.Throws<LicenceRefusedException>(() => svc.RequireDeviceAllowed("tablet", "2")).Message);

        svc.ForgetDevice("phone"); // signed out
        svc.RequireDeviceAllowed("tablet", "2");

        time.Advance(LicenceService.DeviceWindow + TimeSpan.FromMinutes(1)); // both idle for over half an hour
        svc.RequireDeviceAllowed("phone", "1");
        Assert.Equal(1, svc.DevicesInUse);
    }

    [Fact]
    public void Branches_follow_the_plan()
    {
        var svc = Service();
        svc.Install(Sign(Licence(LicenceTier.Gold)));
        Assert.Equal(1, LicencePlans.DefaultLimits(Edition, LicenceTier.Gold).Branches);
        Assert.Contains("1 branch", Assert.Throws<LicenceRefusedException>(() => svc.RequireRoomForBranch(1)).Message);
        svc.Install(Sign(Licence(LicenceTier.Platinum)));
        if (LicencePlans.DefaultLimits(Edition, LicenceTier.Platinum).Branches is null) svc.RequireRoomForBranch(5);
        else Assert.Throws<LicenceRefusedException>(() => svc.RequireRoomForBranch(5));
    }

    [Fact]
    public void Features_and_read_only_refuse_with_reasons()
    {
        var svc = Service();
        svc.Install(Sign(Licence(LicenceTier.Silver)));
        var gold = LicencePlans.Features(Edition).First(f => f.MinTier == LicenceTier.Gold).Key;
        var e = Assert.Throws<LicenceRefusedException>(() => svc.RequireFeature(gold));
        Assert.Equal(gold, e.Feature);
        svc.RequireWritable();

        svc.Install(Sign(Licence(LicenceTier.Silver, expires: Today.AddDays(-31))));
        Assert.Equal("licence-read-only", Assert.Throws<LicenceRefusedException>(svc.RequireWritable).Code);
    }

    [Fact]
    public void The_trial_starts_once_and_is_remembered()
    {
        Assert.Equal(LicenceStatus.Trial, Service().Current.Status);
        time.Advance(TimeSpan.FromDays(31));
        var later = Service(); // a restart a month later
        Assert.Equal(LicenceStatus.TrialOver, later.Current.Status);
        Assert.True(later.Current.ReadOnly);
        later.Install(Sign(Licence()));
        Assert.False(later.Current.ReadOnly);
    }

    [Fact]
    public void A_development_install_starts_no_trial_clock()
    {
        Assert.Equal(LicenceStatus.Development, Service(development: true).Current.Status);
        Assert.False(File.Exists(Path.Combine(folder, LicenceService.StateFileName)));
    }

    [Fact]
    public void A_licence_moved_to_another_computer_starts_its_grace_days_once()
    {
        var first = Service();
        first.Install(Sign(Licence(machine: MachineCode.AnyMachine))); // installed, then replaced by a file for another PC
        File.WriteAllText(first.LicencePath, Sign(Licence(machine: "AAAA-BBBB-CCCC-DDDD")));
        Assert.Equal(LicenceStatus.WrongMachine, Service().Current.Status);
        time.Advance(TimeSpan.FromDays(16));
        Assert.Equal(LicenceStatus.WrongMachineOver, Service().Current.Status);
    }

    [Fact]
    public void The_summary_lists_the_plan_for_the_licence_panel()
    {
        var svc = Service();
        svc.Install(Sign(Licence(LicenceTier.Silver)));
        var sum = LicenceSummary.From(svc, loginsUsed: 2);
        Assert.Equal("Silver", sum.Plan);
        Assert.Equal(LicencePlans.DefaultLimits(Edition, LicenceTier.Silver).Logins, sum.LoginsAllowed);
        Assert.Equal(2, sum.LoginsUsed);
        Assert.Equal(ThisMachine, sum.MachineCode);
        Assert.Empty(sum.Features);
        Assert.Equal(LicencePlans.Features(Edition).Count, sum.Catalogue.Length);
    }

    private sealed class FakeTime(DateOnly start) : TimeProvider
    {
        private DateTimeOffset now = new(start.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(TimeSpan by) => now += by;
    }
}
