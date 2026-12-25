// AllBizERP licence core: keep identical in every app and in D:\ERP\tools\licence.

namespace AllBiz.Licensing;

/// <summary>
/// The public half of AllBizERP's licence signing key (ECDSA P-256), made on 25 Dec 2026 with "allbiz-licence keygen".
/// The private half stays with AllBizERP (outside every repository). Only someone holding it can make a licence file
/// these apps accept. It is not a secret: knowing it doesn't let anyone make licences.
/// </summary>
public static class LicenceKeys
{
    public const string ProductionKeyId = "allbiz-2026";

    public const string ProductionPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEp3Ay2NDOQkpltx0Ww2bi/kAyCNE8
        /XZD2lP1TYd5I0RavDDRIJywde+12xfS17V1+AJDOkK9Rd3qSKx3sdjjGw==
        -----END PUBLIC KEY-----
        """;
}
