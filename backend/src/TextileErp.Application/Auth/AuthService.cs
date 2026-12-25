using System.Security.Cryptography;
using System.Text;
using AllBiz.Licensing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Auth;

public record LoginRequest(string Username, string Password);
public record RefreshRequest(string RefreshToken);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record BranchRef(long Id, string Code, string Name);
public record UserProfile(long Id, string Username, string FullName, string Role, string[] Permissions,
    BranchRef[] Branches, long DefaultBranchId, bool MustChangePassword);
public record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt, UserProfile User);

public class AuthService(IAppDbContext db, ITokenService tokens, IPasswordHasher<User> hasher, ICurrentUser current, LicenceService licence)
{
    /// <param name="deviceKey">The device signing in, counted against the plan's devices (null: not counted).</param>
    public async Task<AuthResponse> LoginAsync(LoginRequest req, CancellationToken ct, string? deviceKey = null)
    {
        var username = (req.Username ?? "").Trim().ToLowerInvariant();
        var user = await db.Set<User>().Include(u => u.Role).FirstOrDefaultAsync(u => u.Username == username, ct);
        if (user is null || !user.IsActive || string.IsNullOrEmpty(req.Password)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            throw new AuthException("Invalid username or password.");

        await CheckLicenceAsync(user, deviceKey, ct);
        user.LastLoginAt = DateTime.UtcNow;
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest req, CancellationToken ct, string? deviceKey = null)
    {
        var hash = Hash(req.RefreshToken);
        var stored = await db.Set<RefreshToken>().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt < DateTime.UtcNow)
            throw new AuthException("Your session has expired. Please sign in again.");

        var user = await db.Set<User>().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive) throw new AuthException("Your account is disabled.");
        await CheckLicenceAsync(user, deviceKey, ct);

        stored.RevokedAt = DateTime.UtcNow; // rotate: each refresh token works once
        return await IssueAsync(user, ct);
    }

    public async Task LogoutAsync(RefreshRequest req, CancellationToken ct, string? deviceKey = null)
    {
        if (deviceKey is not null) licence.ForgetDevice(deviceKey);
        var hash = Hash(req.RefreshToken);
        await db.Set<RefreshToken>().Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);
    }

    public async Task<UserProfile> MeAsync(CancellationToken ct)
    {
        var id = current.RequireUserId();
        var user = await db.Set<User>().Include(u => u.Role).AsNoTracking().FirstAsync(u => u.Id == id, ct);
        return await ProfileAsync(user, ct);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest req, CancellationToken ct)
    {
        var id = current.RequireUserId();
        var user = await db.Set<User>().FirstAsync(u => u.Id == id, ct);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new DomainException("The current password is not correct.");
        PasswordRules.Check(req.NewPassword);
        user.PasswordHash = hasher.HashPassword(user, req.NewPassword);
        user.MustChangePassword = false;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The plan's logins and devices. Only the first N active logins (oldest first, so the owner's) can sign in, and a
    /// new device only while the plan has a device free. Refused sign-ins say why and how to upgrade.
    /// </summary>
    private async Task CheckLicenceAsync(User user, string? deviceKey, CancellationToken ct)
    {
        if (licence.Current.Limits.Logins is not null)
        {
            var active = await db.Set<User>().AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.Id).Select(u => u.Id).ToListAsync(ct);
            licence.RequireLoginAllowed(user.Id.ToString(), active.ConvertAll(id => id.ToString()));
        }
        if (deviceKey is not null) licence.RequireDeviceAllowed(deviceKey, user.Id.ToString());
    }

    private async Task<AuthResponse> IssueAsync(User user, CancellationToken ct)
    {
        var profile = await ProfileAsync(user, ct);
        var (access, expires) = tokens.CreateAccessToken(user, user.Role!, profile.Branches.Select(b => b.Id).ToList());

        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.Set<RefreshToken>().Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Hash(refresh),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(tokens.RefreshTokenDays),
        });
        await db.SaveChangesAsync(ct);
        return new AuthResponse(access, refresh, expires, profile);
    }

    private async Task<UserProfile> ProfileAsync(User user, CancellationToken ct)
    {
        var role = user.Role!;
        var isAll = role.Permissions.Contains(Permissions.All);
        var branches = await db.Set<Branch>().AsNoTracking()
            .Where(b => b.IsActive && (isAll || user.BranchIds.Count == 0 || user.BranchIds.Contains(b.Id)))
            .OrderBy(b => b.Id).Select(b => new BranchRef(b.Id, b.Code, b.Name)).ToArrayAsync(ct);
        var defaultBranch = branches.Any(b => b.Id == user.DefaultBranchId) ? user.DefaultBranchId : branches.FirstOrDefault()?.Id ?? 0;
        return new UserProfile(user.Id, user.Username, user.FullName, role.Name,
            isAll ? [Permissions.All] : role.Permissions.ToArray(), branches, defaultBranch, user.MustChangePassword);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? "")));
}

public static class PasswordRules
{
    public static void Check(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            throw new DomainException("The password must be at least 8 characters.");
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new DomainException("The password must contain letters and numbers.");
    }
}
