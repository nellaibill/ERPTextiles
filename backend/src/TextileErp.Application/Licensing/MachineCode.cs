// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

using System.Security.Cryptography;
using System.Text;

namespace AllBiz.Licensing;

/// <summary>
/// A short code for this computer, such as 3F2A-91C0-7D44-E816, that a licence is tied to. It comes from Windows'
/// own machine id (or /etc/machine-id on Linux), hashed so the raw id is never shown. Reinstalling Windows changes it;
/// the shop then gets a new licence file (the app keeps working for a while meanwhile).
/// </summary>
public static class MachineCode
{
    /// <summary>A licence with this machine works on any computer (for deals on trust).</summary>
    public const string AnyMachine = "*";

    private static string? current;

    public static string Current() => current ??= FromRaw(RawId());

    public static string FromRaw(string raw)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("allbiz-machine-1:" + raw.Trim().ToLowerInvariant())));
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    public static string Normalise(string code) => new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public static bool Matches(string licensed, string machine) =>
        licensed.Trim() == AnyMachine || Normalise(licensed) == Normalise(machine);

    private static string RawId()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
                using var crypto = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                if (crypto?.GetValue("MachineGuid") is string guid && guid.Length > 0) return guid;
            }
            // In Docker, mount the host's /etc/machine-id read-only so the code stays the same across container rebuilds.
            foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
                if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } id) return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // fall through to the computer name
        }
        return "host:" + Environment.MachineName;
    }
}
