using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Ach;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// Nightly ACH run (docs/02-data-model.md, "ACH files: origination, returns and notifications of change", R-109 – R-111): first posts the debits whose
// effective date has come as ACH payments, then builds each lender's Nacha debit file for the next banking day from the ACH bills made 21 days ahead
// (one entry per bill; a billing group's bill is one entry). The file is checked, saved (encrypted, with its trace numbers), and written to the outbound
// folder (Ach:OutboundFolder) for the transmissions team's software to pick up. Run after the billing run.
//
//   dotnet run --project src/Jobs/Sls.Jobs.Ach -- [--as-of 2026-11-30] [--dry-run]
//
//   --as-of    the run date. Default: today in the business time zone (Business:TimeZone). The file is for the next banking day after it.
//   --dry-run  works out and checks every file and prints the report, but posts, saves and writes nothing.
//
// Safe to rerun: a bill with an entry is never built twice, and a posted entry is never posted twice.
// Exit code 0 = everything done, 1 = something was skipped or failed (listed), 2 = bad arguments or setup.

// Settings files sit next to the program, wherever it's started from (a scheduler's working folder varies).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var connectionString = builder.Configuration.GetConnectionString("Sls");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Connection string 'Sls' is not configured.");
    return 2;
}
// Shared encryption key ring (bank account numbers are encrypted with it); run-job.ps1 sets DataProtection__CertificateThumbprint.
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
var summary = await scope.ServiceProvider.GetRequiredService<AchOriginationService>().RunAsync(runDate, dryRun);
var folder = host.Services.GetRequiredService<IConfiguration>()[AchOriginationService.OutboundFolderSetting];

Console.WriteLine($"ACH RUN {(dryRun ? "(DRY RUN, nothing saved) " : "")}for {summary.RunDate:yyyy-MM-dd}; files are for {summary.EffectiveEntryDate:yyyy-MM-dd}");
Console.WriteLine(folder is { Length: > 0 } ? $"Outbound folder: {folder}" : $"No outbound folder is set ({AchOriginationService.OutboundFolderSetting}): files are kept in the database only.");
Console.WriteLine();
Console.WriteLine($"{"Debits posted",-14} {"Amount",10} {"Effective",-10} Result");
foreach (var p in summary.Posted)
    Console.WriteLine($"{p.LoanOrGroup,-14} {p.Amount,10:0.00} {p.EffectiveDate:yyyy-MM-dd} {(p.Posted ? "posted" : "NOT POSTED: " + p.Problem)}");
Console.WriteLine();
Console.WriteLine($"{"Lender",-12} {"File",-40} {"Entries",7} {"Debits",10}");
foreach (var f in summary.Files)
    Console.WriteLine($"{f.LenderCode,-12} {f.FileName,-40} {f.Entries,7} {f.TotalDebit,10:0.00}{(f.Prenotes > 0 ? $"  ({f.Prenotes} prenote{(f.Prenotes == 1 ? "" : "s")})" : "")}{(f.Problem is null ? "" : "  " + f.Problem)}");
foreach (var s in summary.Skipped)
    Console.WriteLine($"SKIPPED {s.LenderCode}: {s.What}: {s.Why}");
Console.WriteLine($"{summary.Posted.Count(p => p.Posted)} debits posted, {summary.Files.Count} files, {summary.Files.Sum(f => f.Entries)} entries, {summary.Skipped.Count} skipped, " +
    $"{summary.Posted.Count(p => !p.Posted) + summary.Files.Count(f => f.Problem is not null)} problems");
return summary.HasProblems ? 1 : 0;
