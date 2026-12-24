using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Infrastructure.Persistence;

public partial class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser? currentUser = null)
    : DbContext(options), IAppDbContext
{
    /// <summary>Entities whose changes are not written to the audit log (too noisy or not useful).</summary>
    private static readonly HashSet<string> NotAudited = ["RefreshToken", "AuditLog", "LoyaltyEntry"];
    private static readonly HashSet<string> IgnoredFields = ["CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "Version", "LastLoginAt"];

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 2);
        b.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        ConfigureFoundation(b);
        ConfigureModules(b);

        foreach (var et in b.Model.GetEntityTypes())
        {
            // Plural snake_case table names: users, audit_logs, stock_movements ...
            if (et.GetTableName() is { } table && !et.IsOwned()) et.SetTableName(Plural(ToSnake(et.ClrType.Name)));
            // Optimistic concurrency on every auditable entity via PostgreSQL's xmin system column.
            if (typeof(AuditableEntity).IsAssignableFrom(et.ClrType))
                b.Entity(et.ClrType).Property(nameof(AuditableEntity.Version)).IsRowVersion();
        }
    }

    private static string ToSnake(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static string Plural(string s) =>
        s.EndsWith("series") ? s
        : s.EndsWith('y') && !"aeiou".Contains(s[^2]) ? s[..^1] + "ies"
        : s.EndsWith('s') || s.EndsWith('x') || s.EndsWith("ch") || s.EndsWith("sh") ? s + "es"
        : s + "s";

    private static void ConfigureFoundation(ModelBuilder b)
    {
        b.Entity<Company>(e =>
        {
            e.Property(x => x.ItemField1).HasMaxLength(30);
            e.Property(x => x.ItemField2).HasMaxLength(30);
            e.Property(x => x.ItemField3).HasMaxLength(30);
            e.Property(x => x.Tagline).HasMaxLength(120);
            e.Property(x => x.UpiId).HasMaxLength(60);
            e.Property(x => x.BillCopyLabel).HasMaxLength(40);
            e.Property(x => x.OwnerPhone).HasMaxLength(10);
            e.Property(x => x.LoyaltyPointsPer100).HasPrecision(9, 2);
            e.Property(x => x.LoyaltyPointValue).HasPrecision(9, 2);
        });
        b.Entity<Branch>(e => e.HasIndex(x => x.Code).IsUnique());
        b.Entity<Location>(e =>
        {
            e.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FinancialYear>(e => e.HasIndex(x => x.Code).IsUnique());
        b.Entity<NumberSeries>(e =>
        {
            e.HasIndex(x => new { x.BranchId, x.FinancialYearId, x.DocCode }).IsUnique();
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Role>(e => e.HasIndex(x => x.Name).IsUnique());
        b.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Changes).HasColumnType("jsonb");
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.Entity, x.EntityId });
        });
    }

    /// <summary>Business modules add their mappings here (one partial file per module).</summary>
    partial void ConfigureModules(ModelBuilder b);

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var userId = currentUser?.UserId;
        var pending = new List<(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry, string Action, string? Changes)>();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is AuditableEntity a)
            {
                if (entry.State == EntityState.Added) { a.CreatedAt = now; a.CreatedBy = userId; }
                else if (entry.State == EntityState.Modified) { a.UpdatedAt = now; a.UpdatedBy = userId; }
            }

            var name = entry.Metadata.ClrType.Name;
            if (entry.Entity is not AuditableEntity || NotAudited.Contains(name)) continue;
            switch (entry.State)
            {
                case EntityState.Added: pending.Add((entry, "Create", null)); break;
                case EntityState.Deleted: pending.Add((entry, "Delete", null)); break;
                case EntityState.Modified:
                    var changes = entry.Properties
                        .Where(p => p.IsModified && !IgnoredFields.Contains(p.Metadata.Name) && !Equals(p.OriginalValue, p.CurrentValue))
                        .ToDictionary(p => p.Metadata.Name, p => p.Metadata.Name == "PasswordHash"
                            ? (object?)"(changed)" : new { from = p.OriginalValue, to = p.CurrentValue });
                    if (changes.Count > 0) pending.Add((entry, "Update", JsonSerializer.Serialize(changes)));
                    break;
            }
        }

        var result = await base.SaveChangesAsync(ct);

        if (pending.Count > 0)
        {
            foreach (var (entry, action, changes) in pending)
                Set<AuditLog>().Add(new AuditLog
                {
                    At = now, UserId = userId, UserName = currentUser?.UserName, Action = action,
                    Entity = entry.Metadata.ClrType.Name, EntityId = ((Entity)entry.Entity).Id.ToString(), Changes = changes,
                });
            await base.SaveChangesAsync(ct);
        }
        return result;
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, CancellationToken ct, params object?[] args)
    {
        await using var cmd = await CreateCommandAsync(sql, args, ct);
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var list = new List<T>();
            while (await reader.ReadAsync(ct)) list.Add(map(reader));
            return list;
        }
        finally { await Database.CloseConnectionAsync(); }
    }

    public async Task<int> ExecuteAsync(string sql, CancellationToken ct, params object?[] args)
    {
        await using var cmd = await CreateCommandAsync(sql, args, ct);
        try { return await cmd.ExecuteNonQueryAsync(ct); }
        finally { await Database.CloseConnectionAsync(); }
    }

    private async Task<NpgsqlCommand> CreateCommandAsync(string sql, object?[] args, CancellationToken ct)
    {
        await Database.OpenConnectionAsync(ct); // ref-counted by EF; closed in the callers
        var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)Database.GetDbConnection())
        {
            Transaction = (NpgsqlTransaction?)Database.CurrentTransaction?.GetDbTransaction(),
        };
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a ?? DBNull.Value });
        return cmd;
    }
}
