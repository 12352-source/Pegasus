using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Ach;
using Sls.Infrastructure;

// ACH return pickup (docs/02-data-model.md, "ACH files: origination, returns and notifications of change", R-112 – R-115): loads the bank's return and notification
// files from the folder the transmissions team drops them in (Ach:InboundFolder). Each file is read once it has stopped changing (Ach:StableSeconds, default 60), matched
// to the debits Pegasus built by trace number, and moved: to processed/<date> when read, or to error with a note when it could not be. Files are never deleted.
//
//   dotnet run --project src/Jobs/Sls.Jobs.AchReturns -- [--dry-run]
//
//   --dry-run  lists what it would load and changes nothing.
//
// Schedule it often (for example every 15 minutes): it does nothing when the folder has no new file. Safe to rerun: a file or a return already loaded is not applied again.
// Exit code 0 = nothing to do, or everything loaded cleanly, 1 = something needs a person (a refused file, an unmatched or review return, an error), 2 = bad arguments or setup.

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

var dryRun = args.Contains("--dry-run");
// --environment <name> is passed by deploy/run-job.ps1 to every job; the host reads it itself, so it is not an error here.
var unknown = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal) && a != "--dry-run" && !a.Equals("--environment", StringComparison.OrdinalIgnoreCase));
if (unknown is not null)
{
    Console.Error.WriteLine($"Unknown option {unknown}.");
    return 2;
}

var configuration = host.Services.GetRequiredService<IConfiguration>();
if (configuration[AchReturnPickup.InboundFolderSetting] is not { Length: > 0 } inbound)
{
    Console.WriteLine($"Nothing to do: {AchReturnPickup.InboundFolderSetting} isn't set.");
    return 0;
}
await using var scope = host.Services.CreateAsyncScope();
var picked = await scope.ServiceProvider.GetRequiredService<AchReturnPickup>().RunAsync(dryRun);
if (picked.Count == 0)
{
    Console.WriteLine($"Nothing to do: no files in {inbound}.");
    return 0;
}

Console.WriteLine($"ACH RETURN PICKUP {(dryRun ? "(DRY RUN, nothing loaded) " : "")}from {inbound}");
foreach (var p in picked)
{
    Console.WriteLine($"{p.FileName}: {p.Outcome}{(p.MovedTo is null ? "" : $" -> {p.MovedTo}")}");
    if (p.Problem is not null) Console.WriteLine($"  PROBLEM: {p.Problem}");
    if (p.Result is { } r && !r.DuplicateFile && r.Refused is null)
    {
        Console.WriteLine($"  {r.Returns} returns: {r.Reversed} reversed, {r.Noted} noted, {r.Unmatched} unmatched, {r.Review} for review, {r.Duplicates} already applied; {r.Notices} notices of change waiting for review");
        foreach (var note in r.Notes) Console.WriteLine($"  - {note}");
    }
}
var attention = picked.Count(p => p.Outcome is "refused" or "error" || p.Result?.NeedsAttention == true);
Console.WriteLine($"{picked.Count(p => p.Outcome == "loaded")} files loaded, {attention} need attention");
return attention > 0 ? 1 : 0;
