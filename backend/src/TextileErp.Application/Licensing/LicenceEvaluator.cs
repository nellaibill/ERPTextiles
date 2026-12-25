// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

using System.Globalization;

namespace AllBiz.Licensing;

public enum LicenceStatus
{
    /// <summary>A development or demo install with no licence file: everything on, no limits, no warnings.</summary>
    Development,
    /// <summary>A real install with no (valid) licence yet: everything on for the trial days.</summary>
    Trial,
    /// <summary>The trial is over with no licence: read-only.</summary>
    TrialOver,
    Active,
    /// <summary>A yearly plan ending within <see cref="LicenceEvaluator.WarnDays"/> days.</summary>
    Expiring,
    /// <summary>The plan has ended; everything still works until the grace period is over.</summary>
    Grace,
    /// <summary>The plan and its grace period have ended: read-only.</summary>
    Expired,
    /// <summary>The licence is for another computer; it still works for <see cref="LicenceEvaluator.MachineGraceDays"/> days.</summary>
    WrongMachine,
    /// <summary>The licence is for another computer and those days are over: read-only.</summary>
    WrongMachineOver,
}

public sealed record LicenceBanner(string Level, string Text)
{
    public const string Info = "info", Warning = "warning", Error = "error";
}

/// <summary>Everything the app needs to know about its licence today.</summary>
public sealed record LicenceState
{
    public required LicenceStatus Status { get; init; }
    public required string Edition { get; init; }
    public LicenceData? Licence { get; init; }
    /// <summary>The plan features are checked against. Development and trial installs get every feature.</summary>
    public LicenceTier Tier { get; init; } = LicenceTier.Platinum;
    public bool AllFeatures { get; init; }
    public LicenceLimits Limits { get; init; } = new();
    /// <summary>Bills, reports and data can be opened, but nothing new can be saved.</summary>
    public bool ReadOnly { get; init; }
    public DateOnly? Ends { get; init; }
    public DateOnly? GraceEnds { get; init; }
    public int? DaysLeft { get; init; }
    public LicenceBanner? Banner { get; init; }
    public required string MachineCode { get; init; }
    public required string SupportPhone { get; init; }
    /// <summary>Why the licence file on disk was not used, if it was not.</summary>
    public string? Problem { get; init; }
    /// <summary>Why saving is refused when <see cref="ReadOnly"/>.</summary>
    public string? ReadOnlyReason { get; init; }

    public string PlanName => Status is LicenceStatus.Development ? "Development (no licence needed)"
        : Licence is null ? "Trial" : LicencePlans.TierName(Edition, Tier);

    public bool Has(string feature)
    {
        if (AllFeatures) return true;
        var f = LicencePlans.Feature(Edition, feature);
        return f is null || f.MinTier <= Tier;
    }

    public IEnumerable<string> EnabledFeatures => LicencePlans.Features(Edition).Where(f => Has(f.Key)).Select(f => f.Key);
}

/// <summary>What the evaluator knows besides the licence: today, this computer and the app's own records.</summary>
public sealed record LicenceContext
{
    public required string Edition { get; init; }
    public required bool DevelopmentMode { get; init; }
    public required DateOnly Today { get; init; }
    public required string MachineCode { get; init; }
    /// <summary>The first day this install ran without a licence (the trial's start).</summary>
    public required DateOnly TrialStarted { get; init; }
    /// <summary>The first day the current licence was seen on a computer it isn't for.</summary>
    public DateOnly? WrongMachineSince { get; init; }
    /// <summary>Why the licence file could not be read, if there is one that could not.</summary>
    public string? FileProblem { get; init; }
}

/// <summary>Works out the licence state. Pure: the same inputs always give the same answer, so it is easy to test.</summary>
public static class LicenceEvaluator
{
    public const int TrialDays = 30;
    public const int MachineGraceDays = 15;
    public const int WarnDays = 30;

    public static LicenceState Evaluate(LicenceData? licence, LicenceContext ctx)
    {
        var problem = ctx.FileProblem;
        if (licence is not null && licence.Edition != ctx.Edition)
        {
            problem = $"The licence file is for the {Editions.Name(licence.Edition)} edition, not {Editions.Name(ctx.Edition)}.";
            licence = null;
        }

        var phone = licence?.SupportPhone ?? LicenceText.DefaultSupportPhone;
        if (licence is null) return Unlicensed(ctx, problem, phone);

        // Clocks turned back don't bring a licence back to life before the day it was issued.
        var today = ctx.Today < licence.Issued ? licence.Issued : ctx.Today;
        var state = new LicenceState
        {
            Status = LicenceStatus.Active,
            Edition = ctx.Edition,
            Licence = licence,
            Tier = licence.Tier,
            Limits = licence.Limits,
            MachineCode = ctx.MachineCode,
            SupportPhone = phone,
            Ends = licence.Expires,
            Problem = problem,
        };

        // A yearly plan: warn before the end, keep working through the grace period, then read-only.
        if (licence.Expires is { } ends)
        {
            var graceEnds = ends.AddDays(licence.GraceDays);
            state = state with { GraceEnds = graceEnds };
            if (today <= ends)
            {
                var left = ends.DayNumber - today.DayNumber;
                state = state with { DaysLeft = left };
                if (left <= WarnDays)
                    state = state with
                    {
                        Status = LicenceStatus.Expiring,
                        Banner = new(LicenceBanner.Warning,
                            $"Your {LicencePlans.TierName(ctx.Edition, licence.Tier)} plan ends on {LicenceText.Date(ends)} ({LicenceText.Days(left)} left). Call {phone} to renew."),
                    };
            }
            else if (today <= graceEnds)
            {
                state = state with
                {
                    Status = LicenceStatus.Grace,
                    DaysLeft = graceEnds.DayNumber - today.DayNumber,
                    Banner = new(LicenceBanner.Error,
                        $"Your {LicencePlans.TierName(ctx.Edition, licence.Tier)} plan ended on {LicenceText.Date(ends)}. Everything keeps working until {LicenceText.Date(graceEnds)}; " +
                        $"after that {LicenceText.GraceAfter(ctx.Edition)}. Call {phone} to renew."),
                };
            }
            else
            {
                var reason = $"Your {LicencePlans.TierName(ctx.Edition, licence.Tier)} plan ended on {LicenceText.Date(ends)} and its grace period is over, so {LicenceText.Stopped(ctx.Edition)}. " +
                             $"You can still open your {LicenceText.StillOpen(ctx.Edition)}. Call {phone} to renew.";
                state = state with { Status = LicenceStatus.Expired, DaysLeft = 0, ReadOnly = true, ReadOnlyReason = reason, Banner = new(LicenceBanner.Error, reason) };
            }
        }

        // The licence is tied to one computer. On another (a new PC, Windows reinstalled) it keeps working for a while.
        if (!MachineCode.Matches(licence.Machine, ctx.MachineCode))
        {
            var since = ctx.WrongMachineSince ?? today;
            var until = since.AddDays(MachineGraceDays);
            if (today <= until)
            {
                if (!state.ReadOnly)
                    state = state with
                    {
                        Status = LicenceStatus.WrongMachine,
                        Banner = new(LicenceBanner.Error,
                            $"This licence is for another computer ({licence.Machine}). This computer's code is {ctx.MachineCode}. " +
                            $"Everything works until {LicenceText.Date(until)}; call {phone} with this code for a new licence file."),
                    };
            }
            else
            {
                var reason = $"This licence is for another computer ({licence.Machine}), so {LicenceText.Stopped(ctx.Edition)} on this one. " +
                             $"You can still open your {LicenceText.StillOpen(ctx.Edition)}. Call {phone} with this computer's code, {ctx.MachineCode}, for a new licence file.";
                state = state with { Status = LicenceStatus.WrongMachineOver, ReadOnly = true, ReadOnlyReason = reason, Banner = new(LicenceBanner.Error, reason) };
            }
        }

        return state;
    }

    private static LicenceState Unlicensed(LicenceContext ctx, string? problem, string phone)
    {
        var state = new LicenceState
        {
            Status = LicenceStatus.Development,
            Edition = ctx.Edition,
            AllFeatures = true,
            MachineCode = ctx.MachineCode,
            SupportPhone = phone,
            Problem = problem,
        };
        if (ctx.DevelopmentMode) return state;

        var trialEnds = ctx.TrialStarted.AddDays(TrialDays);
        var why = problem is null ? "This computer has no licence yet." : problem;
        if (ctx.Today <= trialEnds)
        {
            var left = trialEnds.DayNumber - ctx.Today.DayNumber;
            return state with
            {
                Status = LicenceStatus.Trial,
                Ends = trialEnds,
                DaysLeft = left,
                Banner = new(LicenceBanner.Warning,
                    $"{why} The trial ends on {LicenceText.Date(trialEnds)} ({LicenceText.Days(left)} left). " +
                    $"Call {phone} with this computer's code, {ctx.MachineCode}, for your licence."),
            };
        }

        var reason = $"{why} The {TrialDays}-day trial ended on {LicenceText.Date(trialEnds)}, so {LicenceText.Stopped(ctx.Edition)}. " +
                     $"You can still open your {LicenceText.StillOpen(ctx.Edition)}. Call {phone} with this computer's code, {ctx.MachineCode}, for your licence.";
        return state with { Status = LicenceStatus.TrialOver, Ends = trialEnds, DaysLeft = 0, ReadOnly = true, ReadOnlyReason = reason, Banner = new(LicenceBanner.Error, reason) };
    }
}

/// <summary>Shared wording, so every app says the same thing the same way.</summary>
public static class LicenceText
{
    public const string DefaultSupportPhone = "94868 77453";

    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    public static string Date(DateOnly d) => d.ToString("d MMM yyyy", India);

    /// <summary>What read-only stops, in the edition's own words.</summary>
    public static string Stopped(string edition) => edition == Editions.Staff
        ? "changes are stopped (punches from the fingerprint machine are still taken)"
        : "new bills and changes are stopped";

    /// <summary>What stays open when read-only.</summary>
    public static string StillOpen(string edition) => edition == Editions.Staff
        ? "attendance, registers, payslips and data"
        : "bills, reports and data";

    /// <summary>What happens when the grace period ends.</summary>
    public static string GraceAfter(string edition) => edition == Editions.Staff
        ? "changes stop (punches are still taken), but attendance, registers and payslips stay open"
        : "new bills stop, but your bills and reports stay open";

    public static string Days(int n) => n == 1 ? "1 day" : $"{n} days";

    public static string Limit(int? n, string one, string? many = null) =>
        n is null ? $"any number of {many ?? one + "s"}" : n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";

    public static string LoginsRefused(LicenceState s, int allowed) =>
        $"Your {s.PlanName} plan allows {Limit(allowed, "login")}. Call {s.SupportPhone} to upgrade, or switch off a login you no longer use.";

    public static string DevicesRefused(LicenceState s, int allowed) =>
        $"Your {s.PlanName} plan allows {Limit(allowed, "device")} signed in at a time. Sign out on another device, or call {s.SupportPhone} to upgrade.";

    public static string BranchesRefused(LicenceState s, int allowed) =>
        $"Your {s.PlanName} plan allows {Limit(allowed, "branch", "branches")}. Call {s.SupportPhone} to upgrade.";

    public static string StaffRefused(LicenceState s, int allowed) =>
        $"Your {s.PlanName} plan allows {Limit(allowed, "working staff member", "working staff")}. Call {s.SupportPhone} to upgrade, " +
        "or mark someone who has left as left. Attendance keeps working for everyone already added.";

    public static string FeatureRefused(LicenceState s, string feature)
    {
        var f = LicencePlans.Feature(s.Edition, feature);
        var name = f?.Name ?? feature;
        var needs = LicencePlans.TierName(s.Edition, f?.MinTier ?? LicenceTier.Platinum);
        return $"{name}: this needs the {needs} plan, and you are on {s.PlanName}. Call {s.SupportPhone} to upgrade.";
    }
}
