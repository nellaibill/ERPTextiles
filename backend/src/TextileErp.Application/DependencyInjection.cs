using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TextileErp.Domain;

namespace TextileErp.Application;

public static class DependencyInjection
{
    /// <summary>Registers validators and every concrete *Service class in this assembly (scoped).</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;
        services.AddValidatorsFromAssembly(assembly);
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<Setup.DataSeeder>();

        foreach (var type in assembly.GetTypes().Where(t =>
                     t is { IsClass: true, IsAbstract: false, IsGenericType: false } && t.Name.EndsWith("Service")
                     && t.Namespace != typeof(AllBiz.Licensing.LicenceService).Namespace)) // the licence is one per app, added by the API
            services.AddScoped(type);

        // Every report class plugs into /api/v1/reports.
        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Reports.IReport).IsAssignableFrom(t)))
            services.AddScoped(typeof(Reports.IReport), type);

        return services;
    }
}
