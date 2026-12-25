using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

/// <summary>What the nightly run of deploy\backup.ps1 last wrote to App_Data\backup-status.json.</summary>
public record BackupStatusFile(
    DateTimeOffset? LastAttemptAt, bool Ok, DateTimeOffset? LastSuccessAt, string? File, long? SizeBytes, int? Tables,
    string? CopiedTo, string? Error);

/// <summary>The owner's "last backup" card. State: hidden, none, failed, old, nocopy or ok.</summary>
public record BackupStatusDto(
    string State, string Message, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastAttemptAt, long? SizeBytes,
    string? CopiedTo);

public static class BackupStatus
{
    public const string FileName = "backup-status.json";

    /// <summary>A nightly backup older than a day and a half means last night's did not run.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(36);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The status file in <paramref name="folder"/>, null when there is none. A damaged file reads as a failure.</summary>
    public static BackupStatusFile? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!System.IO.File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<BackupStatusFile>(System.IO.File.ReadAllText(path), Json)
                ?? new BackupStatusFile(null, false, null, null, null, null, null, "The backup status file is empty.");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new BackupStatusFile(null, false, null, null, null, null, null, "The backup status file could not be read.");
        }
    }

    public static BackupStatusDto Evaluate(BackupStatusFile? f, DateTimeOffset now, bool development)
    {
        if (f is null)
            return development
                ? new("hidden", "", null, null, null, null)
                : new("none", "Nightly backups are not set up on this computer. Run deploy\\schedule-backup.ps1 as Administrator, " +
                    "with -CopyTo a USB drive or a second disk.", null, null, null, null);

        string When(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, IndiaTime.Zone).ToString("dd MMM yyyy, h:mm tt");
        var lastGood = f.LastSuccessAt is { } s ? $" The last good backup was on {When(s)}." : " There is no good backup yet.";

        if (!f.Ok)
            return new("failed", $"The last backup failed{(f.LastAttemptAt is { } a ? $" ({When(a)})" : "")}: " +
                $"{f.Error ?? "no reason given"}.{lastGood} Call support today.", f.LastSuccessAt, f.LastAttemptAt, f.SizeBytes, f.CopiedTo);

        if (f.LastSuccessAt is not { } ok || now - ok > MaxAge)
        {
            var days = f.LastSuccessAt is { } t ? Math.Max(1, (int)Math.Floor((now - t).TotalDays)) : 0;
            return new("old", $"No backup for {days} day{(days == 1 ? "" : "s")}.{lastGood} Leave the computer on at night, " +
                "or check the \"TextileErp nightly backup\" task in Task Scheduler.", f.LastSuccessAt, f.LastAttemptAt, f.SizeBytes, f.CopiedTo);
        }

        if (string.IsNullOrWhiteSpace(f.CopiedTo))
            return new("nocopy", $"Backed up on {When(ok)}, but only on this computer. If its disk fails, the backup goes with it: " +
                "add a second copy on a USB drive or another disk (schedule-backup.ps1 -CopyTo).", ok, f.LastAttemptAt, f.SizeBytes, null);

        return new("ok", $"Backed up on {When(ok)}, with a second copy in {f.CopiedTo}.", ok, f.LastAttemptAt, f.SizeBytes, f.CopiedTo);
    }
}

[Route("api/v1/backup-status")]
public class BackupStatusController(ICurrentUser user, IWebHostEnvironment env, IConfiguration config) : ApiController
{
    /// <summary>The owner's dashboard card: did last night's backup work, and is there a second copy?</summary>
    [HttpGet]
    public BackupStatusDto Get()
    {
        user.Require(Permissions.AdminSettings);
        var folder = config["Backup:StatusFolder"] is { Length: > 0 } f
            ? Path.GetFullPath(f, env.ContentRootPath)
            : Path.Combine(env.ContentRootPath, "App_Data");
        return BackupStatus.Evaluate(BackupStatus.Read(folder), DateTimeOffset.Now, env.IsDevelopment());
    }
}
