using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly deferment run (docs/02-data-model.md, "Deferred loans", Q-131): for each open deferment of a deferred loan, the number of days before
// it ends that its type says, makes the repayment terms as pending and marks them for the repayment disclosure (the letter run makes it); the day
// after the deferment ends, the loan becomes active with its due date. If the payment search can't settle the terms, they are made without a
// disclosure and the loan stays deferred until staff review them. Run before the letter run.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Deferment -- [--as-of 2026-11-30] [--dry-run] [--loan 00000018]
//
//   --as-of    the day to run for. Default: today in the business time zone (Business:TimeZone).
//   --dry-run  works it all out and prints the report, but saves nothing.
//   --loan     only this loan (repeat the option for more).
//
// Safe to rerun. Exit code 0 = every deferment done, 1 = some failed (listed), 2 = bad arguments or setup.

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
var summary = await scope.ServiceProvider.GetRequiredService<DefermentRunner>().RunAsync(asOfDate, dryRun, loans.Count > 0 ? loans : null);

Console.WriteLine($"DEFERMENTS {(dryRun ? "(DRY RUN, nothing saved) " : "")}as of {summary.AsOf:yyyy-MM-dd}");
Console.WriteLine($"{"Loan",-10} {"Action",-8} Detail");
foreach (var a in summary.Actions)
    Console.WriteLine($"{a.LoanNumber,-10} {a.Kind,-8} {a.Detail}");
Console.WriteLine($"{summary.DefermentsChecked} open deferments checked, {summary.Actions.Count(a => a.Kind == DefermentRunner.TermsMade)} sets of pending terms made, "
    + $"{summary.Actions.Count(a => a.Kind == DefermentRunner.RepaymentStarted)} loans started repayment, {summary.Actions.Count(a => a.Kind == DefermentRunner.NeedsReview)} need review, {summary.Failures.Count} failed");
foreach (var (loanNumber, problem) in summary.Failures)
    Console.WriteLine($"FAILED {loanNumber}: {problem}");
return summary.Failures.Count == 0 ? 0 : 1;
