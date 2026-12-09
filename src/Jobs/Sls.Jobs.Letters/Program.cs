using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Letters;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly letter run (Q-89, docs/02-data-model.md "The disclosure run"): makes the Loan Repayment Disclosures that are
// waiting: staff requests, new loans, and changed payment terms. A billing group's loans share one; new loans for the
// same borrower and lender loaded since the last run share one. Each is saved with its filled PDF and written to the
// print folder (Letters:PrintFolder), unless it's held (returned mail, no address). Run after the interest job.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Letters -- [--as-of 2026-11-30] [--dry-run]
//
//   --as-of    the disclosure date. Default: today in the business time zone (Business:TimeZone).
//   --dry-run  works it all out (including the PDFs) and prints the report, but saves and writes nothing.
//
// Safe to rerun: a loan's terms are disclosed once (they're then marked SENT), and a request is made once.
// Exit code 0 = every disclosure made, 1 = some couldn't be (listed), 2 = bad arguments or setup.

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

var runDate = asOf ?? host.Services.GetRequiredService<BusinessClock>().Today;
await using var scope = host.Services.CreateAsyncScope();
var summary = await scope.ServiceProvider.GetRequiredService<DisclosureService>().RunAsync(runDate, dryRun);

Console.WriteLine($"REPAYMENT DISCLOSURE RUN {(dryRun ? "(DRY RUN, nothing saved) " : "")}for {summary.RunDate:yyyy-MM-dd}");
Console.WriteLine(summary.PrintFolder is { } folder ? $"Print folder: {folder}" : "No print folder is set (Letters:PrintFolder): disclosures are kept in the database only.");
Console.WriteLine($"{"Doc",-8} {"Reason",-8} {"Account",-12} {"Group",-6} {"Financed",12} {"APR",9}  {"Status",-8} Loans");
foreach (var m in summary.Made)
    Console.WriteLine($"{m.RepaymentDisclosureId?.ToString() ?? "-",-8} {m.Reason,-8} {m.AccountNumber,-12} {m.GroupNumber?.ToString() ?? "",-6} {m.AmountFinanced,12:N2} {m.AnnualPercentageRate,8:0.000}%  {m.Status,-8} "
        + string.Join(", ", m.LoanNumbers) + (m.HeldReason is { } why ? $"  HELD: {why}" : ""));
Console.WriteLine($"{summary.Made.Count} disclosures, {summary.Made.Count(m => m.Status == "HELD")} held, {summary.Problems.Count} not made");
foreach (var note in summary.WaitingForTerms)
    Console.WriteLine($"WAITING {note}");
foreach (var problem in summary.Problems)
    Console.WriteLine($"NOT MADE {problem}");
return summary.Problems.Count == 0 ? 0 : 1;
