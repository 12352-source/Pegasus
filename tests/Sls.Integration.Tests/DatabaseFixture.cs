using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>Lets a test switch who is "signed in".</summary>
public sealed class TestCurrentUser : ICurrentUser
{
    public int UserId { get; set; } = AppUser.SystemUserId;
}

/// <summary>
/// A throwaway SQL Server LocalDB database built from the real migrations, deleted afterwards.
/// Never touches helmsdev02.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly string _connectionString =
        $@"Server=(localdb)\MSSQLLocalDB;Database=Sls_IntegrationTests_{Guid.NewGuid():N};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=20;";

    public string ConnectionString => _connectionString;
    public ServiceProvider Services { get; private set; } = null!;
    public TestCurrentUser CurrentUser { get; } = new();

    /// <summary>Where the billing run writes bills during the tests (Q-97). Deleted afterwards.</summary>
    public string PrintFolder { get; } = Path.Combine(Path.GetTempPath(), $"sls-test-bills-{Guid.NewGuid():N}");

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICurrentUser>(CurrentUser);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{SecurityOptions.Section}:{nameof(SecurityOptions.SsnHmacKey)}"] = Convert.ToBase64String(new byte[32]), // test-only key
            [Sls.Application.Billing.BillingService.PrintFolderSetting] = PrintFolder,
            [Sls.Application.Letters.DisclosureService.PrintFolderSetting] = Path.Combine(PrintFolder, "letters"),
            [Sls.Application.Ach.AchOriginationService.OutboundFolderSetting] = Path.Combine(PrintFolder, "ach"),
        }).Build());
        services.AddSlsInfrastructure(_connectionString);
        services.AddSlsApplication();
        Services = services.BuildServiceProvider();

        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SlsDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SlsDbContext>().Database.EnsureDeletedAsync();
        await Services.DisposeAsync();
        if (Directory.Exists(PrintFolder)) Directory.Delete(PrintFolder, recursive: true);
    }

    /// <summary>Runs <paramref name="action"/> as <paramref name="userId"/> in a fresh scope (fresh permission cache).</summary>
    public async Task<T> AsUser<T>(int userId, Func<IServiceProvider, SlsDbContext, Task<T>> action)
    {
        CurrentUser.UserId = userId;
        try
        {
            await using var scope = Services.CreateAsyncScope();
            return await action(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<SlsDbContext>());
        }
        finally { CurrentUser.UserId = AppUser.SystemUserId; }
    }

    public Task AsUser(int userId, Func<SlsDbContext, Task> action) =>
        AsUser(userId, async (_, db) => { await action(db); return 0; });
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "Database";
}
