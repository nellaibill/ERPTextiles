using TextileErp.Api.Controllers;

namespace TextileErp.Tests.Unit;

/// <summary>The owner's "last backup" card, from the status file that the nightly deploy\backup.ps1 writes.</summary>
public class BackupStatusTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.FromMinutes(330));
    private readonly string folder = Directory.CreateTempSubdirectory("backup-status-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static BackupStatusFile Good(DateTimeOffset at, string? copy = @"E:\ErpBackups") =>
        new(at, true, at, "textile_erp_2027-01-09_220000_daily.dump", 5_000_000, 60, copy, null);

    [Fact]
    public void No_file_on_a_development_machine_hides_the_card()
    {
        var s = BackupStatus.Evaluate(null, Now, development: true);
        Assert.Equal("hidden", s.State);
    }

    [Fact]
    public void No_file_on_a_shop_install_says_backups_are_not_set_up()
    {
        var s = BackupStatus.Evaluate(null, Now, development: false);
        Assert.Equal("none", s.State);
        Assert.Contains("schedule-backup.ps1", s.Message);
    }

    [Fact]
    public void Last_night_with_a_second_copy_is_ok()
    {
        var s = BackupStatus.Evaluate(Good(Now.AddHours(-11)), Now, false);
        Assert.Equal("ok", s.State);
        Assert.Contains(@"E:\ErpBackups", s.Message);
        Assert.Contains("09 Jan 2027, 10:00 PM", s.Message);
    }

    [Fact]
    public void Last_night_without_a_second_copy_asks_for_one()
    {
        var s = BackupStatus.Evaluate(Good(Now.AddHours(-11), copy: null), Now, false);
        Assert.Equal("nocopy", s.State);
        Assert.Contains("-CopyTo", s.Message);
    }

    [Fact]
    public void A_backup_older_than_a_day_and_a_half_is_old()
    {
        var s = BackupStatus.Evaluate(Good(Now.AddDays(-3)), Now, false);
        Assert.Equal("old", s.State);
        Assert.Contains("3 days", s.Message);
        Assert.Contains("TextileErp nightly backup", s.Message);
    }

    [Fact]
    public void A_failed_night_shows_the_reason_and_the_last_good_backup()
    {
        var f = new BackupStatusFile(Now.AddHours(-11), false, Now.AddDays(-1).AddHours(-11), null, 0, 0, null, "pg_dump failed (exit code 1)");
        var s = BackupStatus.Evaluate(f, Now, false);
        Assert.Equal("failed", s.State);
        Assert.Contains("pg_dump failed (exit code 1)", s.Message);
        Assert.Contains("08 Jan 2027", s.Message);
    }

    [Fact]
    public void Reads_the_file_written_by_windows_powershell()
    {
        // As written by backup.ps1 under Windows PowerShell 5.1 (ConvertTo-Json, no BOM).
        File.WriteAllText(Path.Combine(folder, BackupStatus.FileName), """
            {
                "lastAttemptAt":  "2027-01-09T22:00:03.4749187+05:30",
                "ok":  true,
                "lastSuccessAt":  "2027-01-09T22:00:03.4749187+05:30",
                "file":  "textile_erp_2027-01-09_220000_daily.dump",
                "sizeBytes":  12345,
                "tables":  42,
                "copiedTo":  "E:\\ErpBackups",
                "error":  null
            }
            """);
        var f = BackupStatus.Read(folder);
        Assert.NotNull(f);
        Assert.True(f.Ok);
        Assert.Equal(@"E:\ErpBackups", f.CopiedTo);
        Assert.Equal("ok", BackupStatus.Evaluate(f, Now, false).State);
    }

    [Fact]
    public void A_damaged_file_reads_as_a_failure_not_as_no_backups()
    {
        File.WriteAllText(Path.Combine(folder, BackupStatus.FileName), "{ not json");
        var s = BackupStatus.Evaluate(BackupStatus.Read(folder), Now, false);
        Assert.Equal("failed", s.State);
    }
}
