using Sls.Application.LoanLoad;
using Sls.Infrastructure;

namespace Sls.Api;

/// <summary>
/// Developer and operations tasks run as <c>dotnet run --project src/Sls.Api -- &lt;task&gt;</c>:
///   --seed-dev-data                 sample lender, programs and admin users (Development only)
///   --load-sample-loans [people]    up to 25 made-up borrowers with 1-4 loans each, through the loan load (Development only)
///   --create-api-key "&lt;name&gt;" --agency &lt;CODE&gt;   a new API client for an agency (R-29); prints its key once
///   --list-api-keys                 the API clients, with key prefixes (never the keys)
///   --deactivate-api-key "&lt;name&gt;"  switches a client's key off
///   --move-keys-to-database [--from &lt;folder&gt;]  copies the encryption keys this database's data uses from the
///                                   Windows profile to the shared key ring (needs DataProtection:CertificateThumbprint)
/// </summary>
public static class CommandLine
{
    /// <summary>Runs the task named in <paramref name="args"/>. Returns false if there wasn't one.</summary>
    public static async Task<bool> RunAsync(WebApplication app, string[] args)
    {
        var task = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal) && Tasks.Contains(a));
        if (task is null) return false;
        var value = args.SkipWhile(a => a != task).Skip(1).FirstOrDefault();

        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        switch (task)
        {
            case "--seed-dev-data":
                if (!app.Environment.IsDevelopment())
                    throw new InvalidOperationException("Dev seed data can only be loaded in the Development environment.");
                var seeded = await DevDataSeeder.SeedAsync(services.GetRequiredService<SlsDbContext>(), $@"{Environment.UserDomainName}\{Environment.UserName}");
                Console.WriteLine(seeded ? "Dev seed data loaded." : "Dev seed data already present; nothing changed.");
                Console.WriteLine($@"Second administrator for development: {DevDataSeeder.SecondAdminLogin} (website launch profile ""https-second-admin"").");
                break;

            case "--load-sample-loans":
                if (!app.Environment.IsDevelopment())
                    throw new InvalidOperationException("Sample loans can only be loaded in the Development environment.");
                var people = int.TryParse(value, out var n) ? n : 25;
                var result = await SampleLoans.LoadAsync(services, people);
                foreach (var r in result.Results)
                    Console.WriteLine($"{r.SourceLoanId,-14} {r.Status,-10} loan {r.LoanNumber ?? "-",-9} account {r.BorrowerAccountNumber ?? "-",-11} "
                        + string.Join("; ", r.Errors.Concat(r.Warnings).Select(e => $"{e.Field}: {e.Message}")));
                Console.WriteLine($"{result.Received} sent: {result.Loaded} loaded, {result.Duplicates} already there, {result.Rejected} rejected.");
                break;

            case "--create-api-key":
                var agency = args.SkipWhile(a => a != "--agency").Skip(1).FirstOrDefault()
                    ?? throw new ArgumentException($"{task} needs the agency the key sends loans for, e.g. --agency TXHEF");
                var key = await services.GetRequiredService<ApiClientService>().CreateAsync(Required(value, task), agency);
                Console.WriteLine($"API client \"{value}\" created for agency {agency.ToUpperInvariant()}. Its key (shown only now; store it somewhere safe):");
                Console.WriteLine();
                Console.WriteLine("  " + key);
                Console.WriteLine();
                Console.WriteLine($"The caller sends it in the {ApiKeys.HeaderName} header.");
                break;

            case "--list-api-keys":
                foreach (var c in await services.GetRequiredService<ApiClientService>().ListAsync())
                    Console.WriteLine($"{c.Name,-40} {c.AgencyCode,-10} {c.KeyPrefix}…  {(c.IsActive ? "active" : "OFF"),-6}  last used {c.LastUsedAtUtc?.ToString("u") ?? "never"}");
                break;

            case "--deactivate-api-key":
                await services.GetRequiredService<ApiClientService>().DeactivateAsync(Required(value, task));
                Console.WriteLine($"API client \"{value}\" switched off.");
                break;

            case "--move-keys-to-database":
                var folder = args.SkipWhile(a => a != "--from").Skip(1).FirstOrDefault() ?? KeyRingMover.DefaultKeyFolder;
                var certificate = SharedKeyRing.LoadCertificate(app.Configuration, required: true)!;
                var moved = await KeyRingMover.MoveAsync(services.GetRequiredService<SlsDbContext>(), folder,
                    app.Configuration.GetConnectionString("Sls")!, certificate);
                foreach (var id in moved.Moved) Console.WriteLine($"Moved key {id} to the database.");
                foreach (var id in moved.AlreadyShared) Console.WriteLine($"Key {id} was already in the database.");
                foreach (var id in moved.NotFound) Console.WriteLine($"Key {id} is used by the data but isn't in {folder}.");
                Console.WriteLine($"{moved.Readable} of {moved.ValuesFound} encrypted values can be read with the shared keys.");
                break;
        }
        return true;
    }

    private static readonly HashSet<string> Tasks = ["--seed-dev-data", "--load-sample-loans", "--create-api-key", "--list-api-keys", "--deactivate-api-key", "--move-keys-to-database"];

    private static string Required(string? value, string task) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal)
            ? throw new ArgumentException($"{task} needs a name, e.g. {task} \"Origination system\"")
            : value;
}
