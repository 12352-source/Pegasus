using Sls.Application.LoanLoad;
using Sls.Infrastructure;

namespace Sls.Api;

/// <summary>
/// Developer and operations tasks run as <c>dotnet run --project src/Sls.Api -- &lt;task&gt;</c>:
///   --seed-dev-data                 sample lender, programs and admin users (Development only)
///   --load-sample-loans [people]    up to 25 made-up borrowers with 1-4 loans each, through the loan load (Development only)
///   --build-loan-timelines [--dry-run]  builds the Timeline of loans loaded before it existed, once, from the change history (Q-136)
///   --create-api-key "&lt;name&gt;" --agency &lt;CODE&gt;   a new API client for an agency (R-29); prints its key once
///   --list-api-keys                 the API clients, with key prefixes (never the keys) and what each may do
///   --set-api-access "&lt;name&gt;" [--load on|off] [--view on|off] [--contact on|off] [--ach on|off]
///                                   what a key may do (Q-101); switches left out stay as they are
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

            case "--load-demo-scenarios":
                if (!app.Environment.IsDevelopment())
                    throw new InvalidOperationException("The demo scenarios are loaded with the Development environment (and the connection string and keys of the copy to fill).");
                foreach (var line in await DemoScenarios.LoadAsync(services))
                    Console.WriteLine(line);
                break;

            case "--make-demo-return":
            {
                if (!app.Environment.IsDevelopment())
                    throw new InvalidOperationException("A demo return file is made with the Development environment (and the connection string and keys of the copy it is for).");
                string? Value(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
                var trace = Value("--trace") ?? throw new InvalidOperationException("--trace needs the trace number of a debit Pegasus built (see the AchEntries table).");
                var outFolder = Value("--out") ?? throw new InvalidOperationException("--out needs the folder to write the file to, for example the Ach:InboundFolder.");
                Console.WriteLine(await Sls.Application.Ach.DemoReturnFile.MakeAsync(services, trace, Value("--code") ?? "R01", outFolder));
                break;
            }

            case "--build-loan-timelines":
            {
                var dry = args.Contains("--dry-run");
                var built = await services.GetRequiredService<Sls.Application.Servicing.LoanTimelineBackfill>().RunAsync(dry);
                Console.WriteLine($"{(dry ? "Would build" : "Built")} {built.Events} timeline events for {built.Loans} loans that had none.");
                break;
            }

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
                    Console.WriteLine($"{c.Name,-40} {c.AgencyCode,-10} {c.KeyPrefix}…  {(c.IsActive ? "active" : "OFF"),-6}  last used {c.LastUsedAtUtc?.ToString("u") ?? "never",-20}  may: {Describe(c)}");
                break;

            case "--set-api-access":
                var change = new ApiAccessChange(Switch(args, "--load"), Switch(args, "--view"), Switch(args, "--contact"), Switch(args, "--ach"));
                if (change == new ApiAccessChange())
                    throw new ArgumentException($"{task} needs at least one of --load, --view, --contact, --ach followed by on or off");
                var set = await services.GetRequiredService<ApiClientService>().SetAccessAsync(Required(value, task), change);
                Console.WriteLine($"API client \"{set.Name}\" ({set.AgencyCode}) may now: {Describe(set)}.");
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

    private static readonly HashSet<string> Tasks =
        ["--seed-dev-data", "--load-sample-loans", "--load-demo-scenarios", "--make-demo-return", "--build-loan-timelines", "--create-api-key", "--list-api-keys", "--set-api-access", "--deactivate-api-key", "--move-keys-to-database"];

    private static string Required(string? value, string task) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal)
            ? throw new ArgumentException($"{task} needs a name, e.g. {task} \"Origination system\"")
            : value;

    /// <summary>"--view on" → true, "--view off" → false, no --view → null (left as it is).</summary>
    private static bool? Switch(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        if (i < 0) return null;
        return args.ElementAtOrDefault(i + 1)?.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            _ => throw new ArgumentException($"{name} needs on or off after it, e.g. {name} on"),
        };
    }

    internal static string Describe(ApiClientSummary c)
    {
        var can = new List<string>();
        if (c.CanLoadLoans) can.Add("load loans");
        if (c.CanViewAccounts) can.Add("view accounts");
        if (c.CanUpdateContact) can.Add("update contact details");
        if (c.CanUpdateAch) can.Add("change ACH");
        return can.Count == 0 ? "nothing" : string.Join(", ", can);
    }
}
