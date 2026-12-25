// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AllBiz.Licensing;

public sealed class LicenceFileException(string message) : Exception(message);

/// <summary>
/// The public keys a copy of the app trusts, by key id. Licence files are signed with the matching private key, which
/// stays with AllBizERP and is never put in any repository. A new key can be added here before the old one is retired.
/// </summary>
public sealed class LicenceTrust
{
    private readonly Dictionary<string, string> keys;

    public LicenceTrust(IReadOnlyDictionary<string, string> publicKeysPem) => keys = new(publicKeysPem);

    public LicenceTrust(string keyId, string publicKeyPem) : this(new Dictionary<string, string> { [keyId] = publicKeyPem }) { }

    /// <summary>The keys real licence files are signed with.</summary>
    public static LicenceTrust Production { get; } = new(LicenceKeys.ProductionKeyId, LicenceKeys.ProductionPublicKeyPem);

    public bool Knows(string keyId) => keys.ContainsKey(keyId);

    public ECDsa Key(string keyId)
    {
        if (!keys.TryGetValue(keyId, out var pem))
            throw new LicenceFileException("This licence file was signed with a key this version of the software does not know. Update the software, or ask for a new licence file.");
        var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pem);
        return ecdsa;
    }
}

/// <summary>
/// A licence file is a small JSON envelope: the licence itself (as base64url JSON, so its bytes never change) and an
/// ECDSA P-256 / SHA-256 signature over exactly those bytes. Anyone can read it; nobody can change it without the
/// private key.
/// </summary>
public static class LicenceFile
{
    public const string Kind = "allbiz-licence";
    /// <summary>Its name in the app's App_Data folder.</summary>
    public const string FileName = "allbiz.licence";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions Indented = new(Json) { WriteIndented = true };

    private sealed record Envelope(string? Kind, int Version, string? KeyId, string? Payload, string? Signature);

    /// <summary>Signs a licence. Used by the licence tool (and by tests with their own throwaway key).</summary>
    public static string Create(LicenceData licence, ECDsa privateKey, string keyId)
    {
        Validate(licence);
        var payload = JsonSerializer.SerializeToUtf8Bytes(licence, Json);
        var signature = privateKey.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new Envelope(Kind, 1, keyId, ToBase64Url(payload), ToBase64Url(signature)), Indented) + "\n";
    }

    /// <summary>Checks the signature and returns the licence. Throws <see cref="LicenceFileException"/> with a reason a shop can read.</summary>
    public static LicenceData Read(string text, LicenceTrust trust)
    {
        Envelope? env;
        try { env = JsonSerializer.Deserialize<Envelope>(text, Json); }
        catch (JsonException) { env = null; }
        if (env is null || env.Kind != Kind || env.Payload is null || env.Signature is null || env.KeyId is null)
            throw new LicenceFileException("This is not an AllBizERP licence file.");
        if (env.Version != 1)
            throw new LicenceFileException("This licence file is for a newer version of the software. Update the software first.");

        byte[] payload, signature;
        try { (payload, signature) = (FromBase64Url(env.Payload), FromBase64Url(env.Signature)); }
        catch (FormatException) { throw new LicenceFileException("The licence file is damaged. Ask for a fresh copy."); }

        using (var key = trust.Key(env.KeyId))
        {
            if (!key.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new LicenceFileException("The licence file has been changed, or was not issued by AllBizERP. Ask for a fresh copy.");
        }

        LicenceData? licence;
        try { licence = JsonSerializer.Deserialize<LicenceData>(payload, Json); }
        catch (JsonException) { licence = null; }
        if (licence is null) throw new LicenceFileException("The licence file is damaged. Ask for a fresh copy.");
        if (licence.Format != 1) throw new LicenceFileException("This licence file is for a newer version of the software. Update the software first.");
        Validate(licence);
        return licence;
    }

    private static void Validate(LicenceData l)
    {
        if (string.IsNullOrWhiteSpace(l.Id)) throw new LicenceFileException("The licence has no licence number.");
        if (string.IsNullOrWhiteSpace(l.Customer)) throw new LicenceFileException("The licence has no customer name.");
        if (!Editions.All.Contains(l.Edition)) throw new LicenceFileException($"The licence is for an unknown edition ({l.Edition}).");
        if (!Enum.IsDefined(l.Tier)) throw new LicenceFileException("The licence has no plan (Silver, Gold or Platinum).");
        if (l.Plan is not (LicencePlanKinds.OneTime or LicencePlanKinds.Yearly)) throw new LicenceFileException($"Unknown licence type ({l.Plan}).");
        if (l.IsYearly && l.Expires is null) throw new LicenceFileException("A yearly plan needs an end date.");
        if (string.IsNullOrWhiteSpace(l.Machine)) throw new LicenceFileException("The licence names no computer.");
        if (l.GraceDays is < 0 or > 365) throw new LicenceFileException("The grace period must be 0 to 365 days.");
    }

    private static string ToBase64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        var t = s.Trim().Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(t.PadRight(t.Length + (4 - t.Length % 4) % 4, '='));
    }

    /// <summary>The licence as readable text, for the tool's "show" command.</summary>
    public static string Describe(LicenceData l)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Licence    {l.Id}");
        sb.AppendLine($"Customer   {l.Customer}{(l.Shop is null ? "" : $", {l.Shop}")}{(l.Town is null ? "" : $", {l.Town}")}");
        if (l.Phone is not null) sb.AppendLine($"Phone      {l.Phone}");
        sb.AppendLine($"Edition    {Editions.Name(l.Edition)}, {LicencePlans.TierName(l.Edition, l.Tier)} ({(l.IsYearly ? "yearly plan" : "one-time licence")})");
        if (l.Edition == Editions.Staff)
            sb.AppendLine($"Limits     {LicenceText.Limit(l.Limits.Staff, "working staff member", "working staff")}");
        else
            sb.AppendLine($"Limits     {LicenceText.Limit(l.Limits.Logins, "login")}, {LicenceText.Limit(l.Limits.Devices, "device")} at a time, " +
                          $"{LicenceText.Limit(l.Limits.Branches, "branch", "branches")}, {LicenceText.Limit(l.Limits.Companies, "company", "companies")}");
        if (l.Addons.Length > 0) sb.AppendLine($"Add-ons    {string.Join(", ", l.Addons)}");
        sb.AppendLine($"Issued     {LicenceText.Date(l.Issued)}");
        sb.AppendLine($"Ends       {(l.Expires is { } e ? $"{LicenceText.Date(e)} (then {l.GraceDays} days' grace)" : "never")}");
        if (l.SupportUntil is { } s) sb.AppendLine($"Support    until {LicenceText.Date(s)}");
        sb.AppendLine($"Computer   {(l.Machine == MachineCode.AnyMachine ? "any computer" : l.Machine)}");
        return sb.ToString();
    }
}
