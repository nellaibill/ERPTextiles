using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TextileErp.Application;
using TextileErp.Application.Setup;
using TextileErp.Infrastructure.Persistence;

namespace TextileErp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("Default")
                 ?? throw new InvalidOperationException("Connection string 'Default' is missing.");
        services.AddDbContext<AppDbContext>(o => Configure(o, cs));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        return services;
    }

    internal static void Configure(DbContextOptionsBuilder o, string cs) =>
        o.UseNpgsql(cs, n => n.MigrationsHistoryTable("__ef_migrations_history"))
         .UseSnakeCaseNamingConvention();

    /// <summary>Applies pending migrations and seeds required data.</summary>
    public static async Task InitialiseDatabaseAsync(this IServiceProvider services, IConfiguration config)
    {
        await using var scope = services.CreateAsyncScope();
        var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Database");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (config.GetValue("Database:AutoMigrate", true))
        {
            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            if (pending.Count > 0)
            {
                log.LogInformation("Applying {Count} migration(s): {Names}", pending.Count, string.Join(", ", pending));
                await db.Database.MigrateAsync();
            }
        }

        var seeder = scope.ServiceProvider.GetRequiredService<DataSeeder>();
        await seeder.SeedAsync(config["Seed:AdminPassword"] ?? "Admin@123");
        if (config.GetValue("Seed:DemoData", false))
            await seeder.SeedDemoDataAsync();
    }
}

/// <summary>Used by `dotnet ef` at design time. Reads TEXTILE_ERP_DB, else a local default.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("TEXTILE_ERP_DB")
                 ?? "Host=localhost;Port=5432;Database=textile_erp;Username=postgres";
        var o = new DbContextOptionsBuilder<AppDbContext>();
        DependencyInjection.Configure(o, cs);
        return new AppDbContext(o.Options);
    }
}
