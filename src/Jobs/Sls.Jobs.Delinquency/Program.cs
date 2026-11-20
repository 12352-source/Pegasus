using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly delinquency run (docs/02-data-model.md "LoanLateFee", Phase 7): brings every active loan's days past due, amount past due and
// date of first delinquency up to date from its payment schedule, and charges the late fee, one per missed installment, once that
// installment is as late as the program's fee step (Q-113). Run after the interest job.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Delinquency -- [--as-of 2026-11-30] [--dry-run] [--loan 00000018]
//
//   --as-of    the day to measure lateness on. Default: today in the business time zone (Business:TimeZone).
//   --dry-run  works it all out and prints the report, but saves nothing.
//   --loan     only this loan (repeat the option for more). Handy to check one loan.
//
// It also sends the late schedule's emails and makes its letters for the borrower and cosigner (Q-86, Q-87, Q-149). Calls are recorded on the Call Queue page.
// Safe to rerun: an installment already charged is never charged again.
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
var loans = new List<string>();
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
        case "--loan" when i + 1 < args.Length:
            loans.Add(args[++i]);
            break;
        case "--loan":
            Console.Error.WriteLine("--loan needs a loan number.");
            return 2;
    }
}

var asOfDate = asOf ?? host.Services.GetRequiredService<BusinessClock>().Today;
await using var scope = host.Services.CreateAsyncScope();
var summary = await scope.ServiceProvider.GetRequiredService<DelinquencyService>().RunAsync(asOfDate, dryRun, loans.Count > 0 ? loans : null);

Console.WriteLine($"DELINQUENCY {(dryRun ? "(DRY RUN, nothing saved) " : "")}as of {summary.AsOf:yyyy-MM-dd}");
Console.WriteLine($"{"Loan",-10} {"Installment",-12} {"Days late",9} {"Late fee",10}");
foreach (var fee in summary.Fees)
    Console.WriteLine($"{fee.LoanNumber,-10} {fee.InstallmentDueDate.ToString("yyyy-MM-dd"),-12} {fee.DaysLate,9} {fee.Fee,10:0.00}");
Console.WriteLine();
Console.WriteLine($"{"Loan",-10} {"Step",5} {"Action",-7} {"Role",4} {"Result",-8} Detail");
foreach (var n in summary.Notices)
    Console.WriteLine($"{n.LoanNumber,-10} {n.DaysLate,5} {n.ActionCode,-7} {n.RoleCode,4} {n.Status,-8} {n.Detail}");
Console.WriteLine($"{summary.LoansChecked} loans checked, {summary.DelinquentLoans} delinquent, {summary.Fees.Count} late fees charged ({summary.TotalFees:0.00}), {summary.Notices.Count(n => n.Status == "SENT")} emails or letters made, {summary.Notices.Count(n => n.Status != "SENT")} skipped or failed, {summary.Failures.Count} loans failed");
foreach (var (loanNumber, problem) in summary.Failures)
    Console.WriteLine($"FAILED {loanNumber}: {problem}");
return summary.Failures.Count == 0 ? 0 : 1;
