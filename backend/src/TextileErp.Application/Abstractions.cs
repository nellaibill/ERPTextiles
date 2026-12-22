using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using TextileErp.Domain;

namespace TextileErp.Application;

/// <summary>The database as the application layer sees it. Implemented by Infrastructure's AppDbContext.</summary>
public interface IAppDbContext
{
    DbSet<T> Set<T>() where T : class;
    DatabaseFacade Database { get; }
    EntityEntry<T> Entry<T>(T entity) where T : class;
    ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Runs raw SQL with positional parameters ($1, $2, ...) inside the current transaction.</summary>
    Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, CancellationToken ct, params object?[] args);
    Task<int> ExecuteAsync(string sql, CancellationToken ct, params object?[] args);
}

public interface ICurrentUser
{
    long? UserId { get; }
    string? UserName { get; }
    /// <summary>Branch the request works in (X-Branch-Id header, else the user's default).</summary>
    long BranchId { get; }
    bool IsAuthenticated { get; }
    bool Has(string permission);
}

public static class CurrentUserExtensions
{
    public static void Require(this ICurrentUser user, string permission)
    {
        if (!user.Has(permission)) throw new ForbiddenException($"You need the '{permission}' permission.");
    }

    public static long RequireUserId(this ICurrentUser user) =>
        user.UserId ?? throw new ForbiddenException("You are not signed in.");
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAt) CreateAccessToken(User user, Role role, IReadOnlyList<long> branchIds);
    int RefreshTokenDays { get; }
}

public class AuthException(string message) : Exception(message);
