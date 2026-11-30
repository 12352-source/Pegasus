using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Reporting;
using Sls.Infrastructure;

// Nightly forgiveness run (R-123, docs/02-data-model.md "Forgiveness methods, the query, batches and reversal"): posts the saved list of every forgiveness batch that a person
// has submitted, one forgiveness payment per loan, using the loan program's forgiveness payment code. Each loan is checked again first: one that no longer qualifies (paid off,
// owes less than the amount, ...) is skipped with the reason. Run after the delinquency run (so late fees are charged first) and before the bills and the ACH files (so a forgiven
// borrower isn't billed or debited for what was forgiven).
//
//   dotnet run --project src/Jobs/Sls.Jobs.Forgiveness -- [--as-of 2026-11-30] [--dry-run]
//
//   --as-of    the day the forgiveness takes effect. Default: today in the business time zone (Business:TimeZone).
//   --dry-run  works out what it would post and prints it, but changes nothing.
//
// Safe to rerun: a loan's payment and its place on the list are saved together, so a loan is never forgiven twice. A loan that couldn't be posted stays on the list and is tried again.
// Exit code 0 = nothing to do, or everything done, 1 = something needs a person (a batch with a problem, or a loan that couldn't be posted), 2 = bad arguments or setup.

// Settings files sit next to the program, wherever it's started from (a scheduler's working folder varies).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var connectionString = builder.Configuration.GetConnectionString("Sls");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Connection string 'Sls' is not configured.");
    return 2;
}
// Shared encryption key ring; run-job.ps1 sets DataProtection__CertificateThumbprint.
builder.Services.AddSlsInfrastructure(connectionString, SharedKeyRing.LoadCertificate(builder.Configuration, required: false));
builder.Services.AddSlsApplication();
using var host = builder.Build();

DateOnly? asOf = null;
var dryRun = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--dry-run": dryRun = true; break;
        case "--as-of" when i + 1 < args.Length && DateOnly.TryParseExact(args[i + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
            asOf = d;
            i++;
            break;
        case "--as-of":
            Console.Error.WriteLine("--as-of needs a date like 2026-11-30.");
            return 2;
        case "--environment": i++; break; // passed by deploy/run-job.ps1 to every job; the host reads it itself
        case var other when other.StartsWith("--", StringComparison.Ordinal):
            Console.Error.WriteLine($"Unknown option {other}.");
            return 2;
    }
}

await using var scope = host.Services.CreateAsyncScope();
var summary = await scope.ServiceProvider.GetRequiredService<ForgivenessPostingService>().RunAsync(dryRun, asOf);
if (summary.Batches.Count == 0)
{
    Console.WriteLine("Nothing to do: no forgiveness batch is waiting.");
    return 0;
}

Console.WriteLine($"FORGIVENESS RUN{(dryRun ? " (DRY RUN, nothing changed)" : "")}");
foreach (var b in summary.Batches)
{
    if (b.Problem is not null)
    {
        Console.WriteLine($"Batch {b.ForgivenessBatchId}: PROBLEM: {b.Problem}");
        continue;
    }
    Console.WriteLine($"Batch {b.ForgivenessBatchId}: {b.Posted} loans forgiven for {b.Amount:C}, {b.Skipped} skipped, {b.Failed} could not be posted{(b.Finished ? "; the batch is finished" : "")}");
}
return summary.NeedsAttention ? 1 : 0;
