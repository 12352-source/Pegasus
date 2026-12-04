using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sls.Infrastructure;

public static class DependencyInjection
{
    /// <summary>The Data Protection application name: the website and the API share one key ring.</summary>
    public const string ApplicationName = "ScholarshipLoanServicing";

    /// <summary>
    /// The algorithm for NEW encryption keys, named here so a library default can't change it (docs/03 "Encryption": AES-256 with GCM, which also detects tampering).
    /// A key already in the key ring keeps the algorithm it was made with, so everything stored before still opens.
    /// </summary>
    public static AuthenticatedEncryptorConfiguration KeyAlgorithms { get; } = new() { EncryptionAlgorithm = EncryptionAlgorithm.AES_256_GCM };

    /// <param name="keyRingCertificate">
    /// The key ring certificate (<see cref="SharedKeyRing.LoadCertificate"/>): keys are then shared through the
    /// database. Null keeps them in this Windows profile (a developer's PC, tests).
    /// </param>
    public static IServiceCollection AddSlsInfrastructure(this IServiceCollection services, string connectionString,
        X509Certificate2? keyRingCertificate = null)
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
        var dataProtection = services.AddDataProtection().SetApplicationName(ApplicationName).UseCryptographicAlgorithms(KeyAlgorithms);
        if (keyRingCertificate is not null) dataProtection.PersistKeysToSlsDatabase(connectionString, keyRingCertificate);
        services.TryAddSingleton<ISensitiveDataProtector, DataProtectionSensitiveDataProtector>();
        services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.Section);
        services.TryAddSingleton<ISsnHasher, SsnHasher>();
        return services;
    }
}
