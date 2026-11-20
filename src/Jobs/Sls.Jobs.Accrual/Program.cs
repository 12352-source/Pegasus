using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly interest (docs/06-architecture.md): charges every active loan's daily interest up to the as-of
// date and writes one LoanDailyInterest row per loan per day. Run by EventBridge Scheduler as a scheduled container task.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Accrual -- [--as-of 2026-11-30] [--dry-run]
//
//   --as-of    the last day to charge. Default: yesterday in the business time zone (Business:TimeZone),
//              so a run after midnight charges the day just finished.
//   --dry-run  works it all out and prints the report, but saves nothing.
//
// Safe to rerun: a day already charged is never charged again, and a missed night is caught up next run.
// Exit code 0 = every loan done, 1 = some loans failed (listed), 2 = bad arguments or setup.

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

var asOfDate = asOf ?? host.Services.GetRequiredService<BusinessClock>().Today.AddDays(-1);
await using var scope = host.Services.CreateAsyncScope();
var summary = await scope.ServiceProvider.GetRequiredService<AccrualService>().RunAsync(asOfDate, dryRun);

Console.WriteLine($"INTEREST ACCRUAL {(dryRun ? "(DRY RUN, nothing saved) " : $"run {summary.AccrualRunId} ")}through {summary.AsOfDate:yyyy-MM-dd}");
Console.WriteLine($"{"Loan",-10} {"Interest",14}");
foreach (var (loanNumber, interest) in summary.Loans)
    Console.WriteLine($"{loanNumber,-10} {interest,14:0.00}");
Console.WriteLine($"{summary.LoanCount} loans, {summary.TotalInterest:0.00} interest, {summary.FailedCount} failed");
foreach (var (loanNumber, problem) in summary.Failures)
    Console.WriteLine($"FAILED {loanNumber}: {problem}");
return summary.FailedCount == 0 ? 0 : 1;
