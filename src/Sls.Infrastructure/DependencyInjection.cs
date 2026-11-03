using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sls.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSlsInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        // The website registers its signed-in user first; everything else acts as SYSTEM.
        services.TryAddScoped<ICurrentUser, SystemCurrentUser>();
        services.AddScoped<SaveGuardInterceptor>();
        services.AddScoped<AuditStampInterceptor>();
        services.AddScoped<AuditLogInterceptor>();

        // Scoped so each scope (an API request, a website circuit) gets interceptors that know its user.
        // Order matters: permission checks, then created/updated stamping, then the audit trail.
        services.AddDbContextFactory<SlsDbContext>((sp, options) => options
            .UseSqlServer(connectionString)
            .AddInterceptors(
                sp.GetRequiredService<SaveGuardInterceptor>(),
                sp.GetRequiredService<AuditStampInterceptor>(),
                sp.GetRequiredService<AuditLogInterceptor>()),
            ServiceLifetime.Scoped);
        services.TryAddScoped(sp => sp.GetRequiredService<IDbContextFactory<SlsDbContext>>().CreateDbContext());

        services.AddScoped<NumberAssigner>();

        // The website and the API share one key ring, so each can read what the other encrypted.
        services.AddDataProtection().SetApplicationName("ScholarshipLoanServicing");
        services.TryAddSingleton<ISensitiveDataProtector, DataProtectionSensitiveDataProtector>();
        services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.Section);
        services.TryAddSingleton<ISsnHasher, SsnHasher>();
        return services;
    }
}
