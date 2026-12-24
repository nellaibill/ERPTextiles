using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Api.Infrastructure;

/// <summary>
/// A user who must change the starting password (a fresh install's admin, or a user an admin just created) can use
/// only the sign-in endpoints until they do. The screen already asks for the change; this makes the server refuse
/// everything else too, so the well-known first password can't be used to work around it.
/// </summary>
public sealed class PasswordChangeGate(RequestDelegate next)
{
    public const string ClaimType = "pwd";
    public const string Pending = "change";

    public async Task InvokeAsync(HttpContext ctx, IAppDbContext db)
    {
        if (ctx.User.HasClaim(ClaimType, Pending)
            && ctx.Request.Path.StartsWithSegments("/api")
            && !ctx.Request.Path.StartsWithSegments("/api/v1/auth")
            && !ctx.Request.Path.StartsWithSegments("/api/health"))
        {
            // A token issued before the change still carries the claim, so ask the database: the user can carry on at once.
            if (!long.TryParse(ctx.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
                || await db.Set<User>().AsNoTracking().Where(u => u.Id == userId).Select(u => u.MustChangePassword)
                    .FirstOrDefaultAsync(ctx.RequestAborted))
                throw new ForbiddenException("Change your password before using the system.");
        }
        await next(ctx);
    }
}
