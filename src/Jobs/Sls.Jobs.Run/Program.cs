using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.JobRuns;
using Sls.Domain;
using Sls.Infrastructure;
using Sls.Jobs.Run;

// The job launcher and the one-minute heartbeat (R-132 – R-138, docs/02-data-model.md "JobSchedule and the heartbeat").
//
//   Sls.Jobs.Run tick                 the heartbeat: starts every job that is due (run it every minute; several at once are fine)
//   Sls.Jobs.Run <Job>                runs one job: the site hooks, the job program, and the run record
//
//   --target Test|Dev   Test = the install's own settings (UAT). Dev = the Dev database and the print and ACH folders under the install. Default Test.
//   Sls.Jobs.Run nexus-sync [--remove]  makes NexusOrchestrator match the Job Schedule page (adds or corrects Pegasus's jobs; --remove takes them out). Only when Scheduler:Provider is Nexus
//   --nexus             NexusOrchestrator started this run: claim the job against an overlapping run, and exit 0 for a Warning (R-149)
//   --scheduled         the heartbeat started this run: clear the job's "running" mark when it ends (set by the heartbeat, not by hand)
//   --root <folder>     the install folder (the one holding the job folders and hooks). Default: the folder above this program's.
//
// Exit codes: for a job, its own (0 fine, 1 needs a person, 2 bad setup or could not be started), 91 the begin hook failed, 92 the end hook failed; for tick, 0 or 1 (it could not work).

string? Option(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();

if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: Sls.Jobs.Run tick | <Job> [--scheduled] [--target Test|Dev] [--root <folder>]. Jobs: " + string.Join(", ", JobRunRules.Jobs) + ".");
    return 2;
}
var verb = args[0];
var target = Option("--target") ?? "Test";
if (target is not ("Test" or "Dev")) { Console.Error.WriteLine("--target must be Test or Dev."); return 2; }
if (verb is not ("tick" or "nexus-sync") && !JobRunRules.Jobs.Contains(verb)) { Console.Error.WriteLine($"Unknown job {verb}. Jobs: {string.Join(", ", JobRunRules.Jobs)}."); return 2; }
var root = Path.GetFullPath(Option("--root") ?? Path.Combine(AppContext.BaseDirectory, ".."));

// Settings the job programs and this launcher read (as run-job.ps1 set them): a Dev run's database and folders, and the shared key ring certificate.
if (target == "Dev") foreach (var (name, value) in JobLauncher.DevEnvironment(root)) Environment.SetEnvironmentVariable(name, value);
if (JobLauncher.FindKeyRingThumbprint() is { } thumbprint) Environment.SetEnvironmentVariable("DataProtection__CertificateThumbprint", thumbprint);

// Settings files sit next to the program, wherever it's started from (a scheduler's working folder varies).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
builder.Configuration.AddJsonFile($"appsettings.{target}.json", optional: true);
builder.Configuration.AddEnvironmentVariables(); // after the files, so an environment variable overrides them
var connectionString = builder.Configuration.GetConnectionString("Sls");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Connection string 'Sls' is not configured.");
    return 2;
}
builder.Services.AddSlsInfrastructure(connectionString, SharedKeyRing.LoadCertificate(builder.Configuration, required: false));
builder.Services.AddSlsApplication();
using var host = builder.Build();
await using var scope = host.Services.CreateAsyncScope();
var scheduler = scope.ServiceProvider.GetRequiredService<JobSchedulerService>();

if (verb == "tick")
{
    try
    {
        var (selfExe, selfArgs) = ProcessJobStarter.Self();
        var result = await scheduler.TickAsync(new ProcessJobStarter(selfExe, selfArgs, Option("--root")), target, Environment.MachineName);
        if (result.Started.Count + result.Skipped.Count > 0) // a quiet minute prints nothing, so Task Scheduler's history stays readable
            Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} started: {(result.Started.Count == 0 ? "none" : string.Join(", ", result.Started))}"
                + (result.Skipped.Count == 0 ? "" : $"; skipped: {string.Join("; ", result.Skipped)}"));
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"The heartbeat could not run: {ex.Message}");
        return 1;
    }
}

if (verb == "nexus-sync")
{
    var nexus = scope.ServiceProvider.GetRequiredService<NexusScheduler>();
    if (!nexus.Enabled) { Console.Error.WriteLine("Scheduler:Provider is not Nexus, so there is nothing to sync."); return 2; }
    try
    {
        if (args.Contains("--remove"))
        {
            foreach (var d in JobScheduleRules.Defaults) await nexus.RemoveAsync(d.JobName);
            Console.WriteLine("Pegasus's jobs were taken out of Nexus.");
        }
        else
        {
            await scope.ServiceProvider.GetRequiredService<JobScheduleService>().EnsureDefaultsAsync();
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SlsDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            var rows = await db.JobSchedules.AsNoTracking().ToListAsync();
            var done = await nexus.ReconcileAsync(rows);
            Console.WriteLine(done.Count == 0 ? "Nexus already matches the Job Schedule page." : string.Join(Environment.NewLine, done));
        }
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Nexus sync failed: {ex.Message}");
        return 1;
    }
}

return await JobLauncher.RunAsync(new LaunchOptions(verb, target, args.Contains("--scheduled"), root, Nexus: args.Contains("--nexus")), scope.ServiceProvider.GetRequiredService<JobRunRecorder>(), scheduler);
