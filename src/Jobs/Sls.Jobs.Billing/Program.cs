using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Billing;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly billing run (Q-97, docs/02-data-model.md "The billing run"): makes the monthly bills that are due, each
// a set number of days (the loan program's BillDaysBeforeDue) before its due date. A billing group's loans share a
// bill. Each bill is saved with its filled PDF and written to the print folder (Billing:PrintFolder), unless it's
// held (returned mail, no address). Run after the interest job, so balances include yesterday's interest.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Billing -- [--as-of 2026-11-30] [--dry-run]
//
//   --as-of    the bill date. Default: today in the business time zone (Business:TimeZone).
//   --dry-run  works it all out (including the PDFs) and prints the report, but saves and writes nothing.
//
// Safe to rerun: a loan is billed once per due date, and a missed night is caught up next run.
// Exit code 0 = every bill made, 1 = some couldn't be (listed), 2 = bad arguments or setup.

// Settings files sit next to the program, wherever it's started from (a scheduler's working folder varies).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var connectionString = builder.Configuration.GetConnectionString("Sls");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Connection string 'Sls' is not configured.");
    return 2;
}
// Shared encryption key ring (the email password is encrypted with it); run-job.ps1 sets DataProtection__CertificateThumbprint.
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
    }
}

var billedDate = asOf ?? host.Services.GetRequiredService<BusinessClock>().Today;
await using var scope = host.Services.CreateAsyncScope();
// Q-106: every active loan is in a billing group before bills are made, so none is missed (loans are grouped when loaded; this catches any that weren't).
var grouping = dryRun ? null : await scope.ServiceProvider.GetRequiredService<BillingGroupAssigner>().AssignAllAsync();
var summary = await scope.ServiceProvider.GetRequiredService<BillingService>().RunAsync(billedDate, dryRun);

Console.WriteLine($"BILLING RUN {(dryRun ? "(DRY RUN, nothing saved) " : "")}for {summary.BilledDate:yyyy-MM-dd}");
Console.WriteLine(summary.PrintFolder is { } folder ? $"Print folder: {folder}" : "No print folder is set (Billing:PrintFolder): bills are kept in the database only.");
if (grouping is not null && (grouping.Assigned > 0 || grouping.Problems.Count > 0))
    Console.WriteLine($"Billing groups: {grouping.Assigned} loan(s) put in a group, {grouping.Problems.Count} couldn't be.");
foreach (var problem in grouping?.Problems ?? [])
    Console.WriteLine($"NOT GROUPED {problem}");
Console.WriteLine($"{"Bill",-8} {"Account",-12} {"Group",-6} {"Due",-10} {"Total due",12}  {"Status",-8} Loans");
foreach (var b in summary.Made)
    Console.WriteLine($"{b.BillingStatementId?.ToString() ?? "-",-8} {b.AccountNumber,-12} {b.GroupNumber?.ToString() ?? "",-6} {b.DueDate:yyyy-MM-dd} {b.TotalDue,12:N2}  {b.PrintStatus,-8} "
        + string.Join(", ", b.LoanNumbers) + (b.HeldReason is { } why ? $"  HELD: {why}" : ""));
Console.WriteLine($"{summary.Made.Count} bills, {summary.Made.Count(b => b.PrintStatus == "HELD")} held, {summary.Problems.Count} not made");
foreach (var problem in summary.Problems)
    Console.WriteLine($"NOT MADE {problem}");
return summary.Problems.Count == 0 ? 0 : 1;
