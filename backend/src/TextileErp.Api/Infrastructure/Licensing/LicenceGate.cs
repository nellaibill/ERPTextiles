// AllBizERP licence web glue: the same in every app's API project (only the route table differs, and it lives in each app).
// Master copy: D:\ERP\tools\licence\src\Web\LicenceGate.cs.txt

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace AllBiz.Licensing.Web;

/// <summary>
/// A route that needs a feature. Pattern segments match one by one ("*" matches any one segment); longer paths match too
/// unless <paramref name="exact"/>. <paramref name="writesOnly"/>: reading stays open (lists other screens also use).
/// </summary>
public sealed class LicenceRoute(string pattern, string feature, bool writesOnly = false, Func<HttpContext, bool>? when = null, bool exact = false)
{
    private readonly string[] segments = pattern.Trim('/').Split('/');

    public string Pattern { get; } = pattern;
    public string Feature { get; } = feature;

    public bool Matches(HttpContext ctx)
    {
        if (writesOnly && LicenceGate.IsRead(ctx.Request.Method)) return false;
        var parts = (ctx.Request.Path.Value ?? "").Trim('/').Split('/');
        if (parts.Length < segments.Length || (exact && parts.Length != segments.Length)) return false;
        for (var i = 0; i < segments.Length; i++)
            if (segments[i] != "*" && !string.Equals(segments[i], parts[i], StringComparison.OrdinalIgnoreCase)) return false;
        return when?.Invoke(ctx) ?? true;
    }
}

/// <summary>Each app's licence rules for the HTTP side: which routes need which feature and which are never gated.</summary>
public sealed class LicenceRouteTable
{
    /// <summary>Paths that always work, even on a read-only install: signing in and out, the licence itself, health.</summary>
    public required string[] AlwaysAllowed { get; init; }
    public required LicenceRoute[] Routes { get; init; }
    /// <summary>Whether a signed-in user's device counts towards the plan's devices (the restaurant's website customers don't).</summary>
    public Func<ClaimsPrincipal, bool> CountsAsDevice { get; init; } = _ => true;

    public bool IsAlwaysAllowed(PathString path) => AlwaysAllowed.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Runs after sign-in is checked. Refuses features the plan doesn't include and, once the licence has ended, anything
/// that saves (GET still works, so bills, reports and data stay open). Also notes which devices are in use.
/// </summary>
public sealed class LicenceGate(RequestDelegate next, LicenceService licence, LicenceRouteTable table)
{
    public const string DeviceHeader = "X-Device-Id";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        if (!path.StartsWithSegments("/api") || table.IsAlwaysAllowed(path))
        {
            await next(ctx);
            return;
        }

        if (ctx.User.Identity?.IsAuthenticated == true && table.CountsAsDevice(ctx.User))
            licence.SeenDevice(DeviceKey(ctx), UserKey(ctx.User) ?? "?");

        var state = licence.Current;
        foreach (var route in table.Routes)
        {
            if (!route.Matches(ctx) || state.Has(route.Feature)) continue;
            await RefuseAsync(ctx, LicenceText.FeatureRefused(state, route.Feature), "licence-feature", route.Feature);
            return;
        }

        if (state.ReadOnly && !IsRead(ctx.Request.Method))
        {
            await RefuseAsync(ctx, state.ReadOnlyReason ?? "The licence does not allow changes.", "licence-read-only", null);
            return;
        }

        await next(ctx);
    }

    public static bool IsRead(string method) => HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

    /// <summary>The same 403 shape every app's screens already show: title and detail carry the reason.</summary>
    public static Task RefuseAsync(HttpContext ctx, string message, string code, string? feature)
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return ctx.Response.WriteAsJsonAsync(new { status = 403, title = message, detail = message, message, code, feature },
            options: null, contentType: "application/problem+json");
    }

    /// <summary>
    /// The browser's own id (the screens keep a random id in local storage and send it with every request), or failing
    /// that the address and browser, so a device counts once however many tabs or users it has.
    /// </summary>
    public static string DeviceKey(HttpContext ctx)
    {
        var id = ctx.Request.Headers[DeviceHeader].ToString().Trim();
        if (id.Length is > 0 and <= 64 && id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')) return "id:" + id;
        var ua = ctx.Request.Headers.UserAgent.ToString();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ua)))[..12];
        return $"ip:{ctx.Connection.RemoteIpAddress}|{hash}";
    }

    public static string? UserKey(ClaimsPrincipal user) =>
        (user.FindFirst("sub") ?? user.FindFirst(ClaimTypes.NameIdentifier))?.Value;
}
