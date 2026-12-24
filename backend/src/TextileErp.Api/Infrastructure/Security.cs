using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Api.Infrastructure;

public class JwtOptions
{
    public string Issuer { get; set; } = "TextileErp";
    public string Audience { get; set; } = "TextileErp";
    /// <summary>Where the signing key is kept. Created with a random key on first start.</summary>
    public string KeyFile { get; set; } = "App_Data/jwt.key";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 7;
}

public static class SecurityKeys
{
    public static SymmetricSecurityKey Load(JwtOptions opt, string contentRoot)
    {
        var path = Path.IsPathRooted(opt.KeyFile) ? opt.KeyFile : Path.Combine(contentRoot, opt.KeyFile);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
        }
        return new SymmetricSecurityKey(Convert.FromBase64String(File.ReadAllText(path).Trim()));
    }
}

public class TokenService(JwtOptions options, SymmetricSecurityKey key) : ITokenService
{
    public int RefreshTokenDays => options.RefreshTokenDays;

    public (string Token, DateTime ExpiresAt) CreateAccessToken(User user, Role role, IReadOnlyList<long> branchIds)
    {
        var expires = DateTime.UtcNow.AddMinutes(options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Name, user.Username),
            new("role", role.Name),
            new("branches", string.Join(',', branchIds)),
            new("branch", user.DefaultBranchId.ToString()),
        };
        var perms = role.Permissions.Contains(Permissions.All) ? [Permissions.All] : role.Permissions;
        claims.AddRange(perms.Select(p => new Claim("perm", p)));
        // Checked by PasswordChangeGate: until the starting password is changed, only the sign-in endpoints work.
        if (user.MustChangePassword) claims.Add(new Claim(PasswordChangeGate.ClaimType, PasswordChangeGate.Pending));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}

public class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;
    public long? UserId => long.TryParse(Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;
    public string? UserName => Principal?.FindFirst(JwtRegisteredClaimNames.Name)?.Value;

    public bool Has(string permission)
    {
        if (Principal is null) return false;
        return Principal.Claims.Any(c => c.Type == "perm" && (c.Value == Permissions.All || c.Value == permission));
    }

    public long BranchId
    {
        get
        {
            var ctx = accessor.HttpContext;
            if (ctx is null || !IsAuthenticated) return 0;
            var allowed = (Principal!.FindFirst("branches")?.Value ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
            if (long.TryParse(ctx.Request.Headers["X-Branch-Id"].FirstOrDefault(), out var requested))
            {
                if (allowed.Count > 0 && !allowed.Contains(requested))
                    throw new ForbiddenException("You do not have access to this branch.");
                return requested;
            }
            return long.TryParse(Principal.FindFirst("branch")?.Value, out var def) && def > 0 ? def : allowed.FirstOrDefault();
        }
    }
}

public static class SecurityExtensions
{
    public static IServiceCollection AddSecurity(this IServiceCollection services, IConfiguration config, string contentRoot)
    {
        var opt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        var key = SecurityKeys.Load(opt, contentRoot);
        services.AddSingleton(opt);
        services.AddSingleton<ITokenService>(new TokenService(opt, key));
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = opt.Issuer,
                ValidAudience = opt.Audience,
                IssuerSigningKey = key,
                ClockSkew = TimeSpan.FromMinutes(1),
                NameClaimType = JwtRegisteredClaimNames.Name,
                RoleClaimType = "role",
            };
        });
        services.AddAuthorization();
        return services;
    }
}
