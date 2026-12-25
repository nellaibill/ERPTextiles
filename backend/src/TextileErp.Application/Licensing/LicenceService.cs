// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

using System.Collections.Concurrent;
using System.Text.Json;

namespace AllBiz.Licensing;

/// <summary>A request the licence does not allow. Each app turns it into a 403 with the message as the reason.</summary>
public sealed class LicenceRefusedException(string message, string code, string? feature = null) : Exception(message)
{
    public string Code { get; } = code;
    public string? Feature { get; } = feature;
}

public sealed class LicenceOptions
{
    /// <summary>One of <see cref="Editions"/>.</summary>
    public string Edition { get; set; } = "";
    /// <summary>Folder holding the licence file and the small state file (the app's App_Data).</summary>
    public string Folder { get; set; } = "";
    /// <summary>Development and demo installs run without a licence file (with everything on).</summary>
    public bool DevelopmentMode { get; set; }
}

/// <summary>
/// The app's licence: reads and installs the licence file, keeps the trial start in a state file beside it, and answers
/// "may this happen?" for features, logins, devices and branches. One per app (singleton); safe to use from any thread.
/// </summary>
public sealed class LicenceService
{
    public const string StateFileName = "licence-state.json";
    /// <summary>A device counts as signed in while it has used the app within this time.</summary>
    public static readonly TimeSpan DeviceWindow = TimeSpan.FromMinutes(30);

    private readonly LicenceOptions options;
    private readonly LicenceTrust trust;
    private readonly TimeProvider time;
    private readonly Func<string> machineCode;
    private readonly object gate = new();
    private readonly ConcurrentDictionary<string, DeviceSeen> devices = new();

    private LicenceState? cached;
    private DateTime cachedAt;
    private DateTime fileStamp;

    public LicenceService(LicenceOptions options, LicenceTrust trust, TimeProvider? time = null, Func<string>? machineCode = null)
    {
        if (!Editions.All.Contains(options.Edition)) throw new ArgumentException($"Unknown edition '{options.Edition}'.", nameof(options));
        this.options = options;
        this.trust = trust;
        this.time = time ?? TimeProvider.System;
        this.machineCode = machineCode ?? MachineCode.Current;
    }

    public string Edition => options.Edition;
    public string LicencePath => Path.Combine(options.Folder, LicenceFile.FileName);
    private string StatePath => Path.Combine(options.Folder, StateFileName);
    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>Today's licence state. Worked out again each minute, so a new day or a copied-in file is noticed.</summary>
    public LicenceState Current
    {
        get
        {
            var now = time.GetUtcNow().UtcDateTime;
            var c = cached;
            if (c is not null && now - cachedAt < TimeSpan.FromMinutes(1)) return c;
            lock (gate)
            {
                var stamp = File.Exists(LicencePath) ? File.GetLastWriteTimeUtc(LicencePath) : DateTime.MinValue;
                if (cached is null || now - cachedAt >= TimeSpan.FromMinutes(1) || stamp != fileStamp)
                {
                    cached = Evaluate();
                    cachedAt = now;
                    fileStamp = stamp;
                }
                return cached;
            }
        }
    }

    /// <summary>Checks a licence file's text and, if it is for this edition and this computer, makes it the licence.</summary>
    public LicenceState Install(string fileText)
    {
        var licence = LicenceFile.Read(fileText, trust);
        if (licence.Edition != options.Edition)
            throw new LicenceFileException($"This licence file is for the {Editions.Name(licence.Edition)} edition, not {Editions.Name(options.Edition)}.");
        var machine = machineCode();
        if (!MachineCode.Matches(licence.Machine, machine))
            throw new LicenceFileException($"This licence file is for another computer ({licence.Machine}). This computer's code is {machine}; ask for a licence file made for it.");

        lock (gate)
        {
            Directory.CreateDirectory(options.Folder);
            var temp = LicencePath + ".new";
            File.WriteAllText(temp, fileText);
            File.Move(temp, LicencePath, overwrite: true);
            cached = null;
        }
        return Current;
    }

    // ------------------------------------------------------------------ checks

    public string? FeatureRefusal(string feature)
    {
        var s = Current;
        return s.Has(feature) ? null : LicenceText.FeatureRefused(s, feature);
    }

    public void RequireFeature(string feature)
    {
        if (FeatureRefusal(feature) is { } why) throw new LicenceRefusedException(why, "licence-feature", feature);
    }

    /// <summary>Refuses saving anything once the licence has ended (bills and reports can still be opened).</summary>
    public void RequireWritable()
    {
        var s = Current;
        if (s.ReadOnly) throw new LicenceRefusedException(s.ReadOnlyReason ?? "The licence does not allow changes.", "licence-read-only");
    }

    /// <summary>Before adding a login or switching one back on: <paramref name="activeLogins"/> is how many are on now.</summary>
    public void RequireRoomForLogin(int activeLogins)
    {
        var s = Current;
        if (s.Limits.Logins is { } max && activeLogins >= max)
            throw new LicenceRefusedException(LicenceText.LoginsRefused(s, max), "licence-logins");
    }

    /// <summary>
    /// At sign-in: only the first N active logins (oldest first, so the owner's comes first) may sign in. That keeps the
    /// limit even when there were more logins before the licence was added.
    /// </summary>
    public void RequireLoginAllowed(string userKey, IReadOnlyList<string> activeUserKeysOldestFirst)
    {
        var s = Current;
        if (s.Limits.Logins is not { } max) return;
        var position = activeUserKeysOldestFirst.ToList().IndexOf(userKey);
        if (position >= max) throw new LicenceRefusedException(LicenceText.LoginsRefused(s, max), "licence-logins");
    }

    /// <summary>At sign-in from a device: refused when the plan's devices are all in use by other devices.</summary>
    public void RequireDeviceAllowed(string deviceKey, string userKey)
    {
        var s = Current;
        Prune();
        if (s.Limits.Devices is { } max && !devices.ContainsKey(deviceKey) && devices.Count >= max)
            throw new LicenceRefusedException(LicenceText.DevicesRefused(s, max), "licence-devices");
        SeenDevice(deviceKey, userKey);
    }

    public void SeenDevice(string deviceKey, string userKey) =>
        devices[deviceKey] = new DeviceSeen(userKey, time.GetUtcNow().UtcDateTime);

    public void ForgetDevice(string deviceKey) => devices.TryRemove(deviceKey, out _);

    public int DevicesInUse
    {
        get { Prune(); return devices.Count; }
    }

    /// <summary>
    /// AllBiz Staff: why one more working employee can't be added (or one who left brought back), or null when there is
    /// room. <paramref name="workingStaff"/> is how many are marked as working now. Nothing else is ever refused for
    /// being over: punches and attendance keep working for everyone already added.
    /// </summary>
    public string? StaffRefusal(int workingStaff)
    {
        var s = Current;
        return s.Limits.Staff is { } max && workingStaff >= max ? LicenceText.StaffRefused(s, max) : null;
    }

    public void RequireRoomForStaff(int workingStaff)
    {
        if (StaffRefusal(workingStaff) is { } why) throw new LicenceRefusedException(why, "licence-staff");
    }

    public void RequireRoomForBranch(int activeBranches)
    {
        var s = Current;
        if (s.Limits.Branches is { } max && activeBranches >= max)
            throw new LicenceRefusedException(LicenceText.BranchesRefused(s, max), "licence-branches");
    }

    private void Prune()
    {
        var cutoff = time.GetUtcNow().UtcDateTime - DeviceWindow;
        foreach (var (key, seen) in devices)
            if (seen.At < cutoff) devices.TryRemove(key, out _);
    }

    private sealed record DeviceSeen(string User, DateTime At);

    // ------------------------------------------------------------------ evaluation and the state file

    private LicenceState Evaluate()
    {
        LicenceData? licence = null;
        string? problem = null;
        if (File.Exists(LicencePath))
        {
            try { licence = LicenceFile.Read(File.ReadAllText(LicencePath), trust); }
            catch (LicenceFileException e) { problem = e.Message; }
            catch (IOException e) { problem = "The licence file could not be read: " + e.Message; }
        }

        var today = Today;
        var machine = machineCode();
        var st = ReadState();
        var changed = false;

        DateOnly trialStarted;
        if (st.TrialStarted is { } started) trialStarted = started;
        else if (options.DevelopmentMode && licence is null) trialStarted = today; // don't start a trial clock on a dev install
        else { trialStarted = today; st = st with { TrialStarted = today }; changed = true; }

        DateOnly? wrongSince = null;
        if (licence is not null && !MachineCode.Matches(licence.Machine, machine))
        {
            var key = $"{licence.Id}|{MachineCode.Normalise(machine)}";
            if (st.WrongMachineKey == key && st.WrongMachineSince is { } since) wrongSince = since;
            else { wrongSince = today; st = st with { WrongMachineKey = key, WrongMachineSince = today }; changed = true; }
        }

        if (changed) WriteState(st);

        return LicenceEvaluator.Evaluate(licence, new LicenceContext
        {
            Edition = options.Edition,
            DevelopmentMode = options.DevelopmentMode,
            Today = today,
            MachineCode = machine,
            TrialStarted = trialStarted,
            WrongMachineSince = wrongSince,
            FileProblem = problem,
        });
    }

    private sealed record StateFile
    {
        public DateOnly? TrialStarted { get; init; }
        public string? WrongMachineKey { get; init; }
        public DateOnly? WrongMachineSince { get; init; }
    }

    private StateFile ReadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<StateFile>(File.ReadAllText(StatePath), LicenceFile.Json) ?? new StateFile();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new StateFile();
    }

    private void WriteState(StateFile st)
    {
        try
        {
            Directory.CreateDirectory(options.Folder);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(st, LicenceFile.Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
