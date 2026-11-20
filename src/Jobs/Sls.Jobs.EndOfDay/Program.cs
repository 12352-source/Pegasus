using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sls.Application;
using Sls.Application.Reporting;
using Sls.Application.Servicing;
using Sls.Infrastructure;

// End of day (docs/09-reports.md): snapshots every loan's balances and checks that the day's transactions
// explain every change to principal, interest and late fees. Anything else is an advice.
//
//   dotnet run --project src/Jobs/Sls.Jobs.EndOfDay -- [--business-date 2026-11-30]
//
//   --business-date  the day to check. Default: the business day that ended at the latest cutoff
//                    (setting BusinessDayCutoff, in the business time zone).
//
// Schedule it often (for example every 15 minutes): it does nothing until a business day has ended, then
// checks that day once, so changing the cutoff setting needs no schedule change. If it missed days, the next
// run covers all of them. The first run ever is a baseline: it records balances without checking them.
// Exit code 0 = checked with no advices (or nothing to do), 1 = advices found, 2 = bad arguments or setup.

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

DateOnly? businessDate = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--business-date" when i + 1 < args.Length && DateOnly.TryParseExact(args[i + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
            businessDate = d;
            i++;
            break;
        case "--business-date":
            Console.Error.WriteLine("--business-date needs a date like 2026-11-30.");
            return 2;
    }
}

await using var scope = host.Services.CreateAsyncScope();
var services = scope.ServiceProvider;
var endOfDay = services.GetRequiredService<EndOfDayService>();
EndOfDayResult result;
try
{
    if (businessDate is { } day)
    {
        var business = services.GetRequiredService<BusinessClock>();
        var cutoff = await services.GetRequiredService<SystemSettingService>().BusinessDayCutoffAsync();
        var (lastEnded, _) = Sls.Domain.CashNonCashRules.LastEndedDay(business.Now, cutoff);
        if (day > lastEnded)
        {
            Console.Error.WriteLine($"Business day {day:yyyy-MM-dd} hasn't ended yet (the latest one to end is {lastEnded:yyyy-MM-dd}).");
            return 2;
        }
        var cutoffLocal = day.ToDateTime(cutoff).AddDays(cutoff == TimeOnly.MinValue ? 1 : 0);
        result = await endOfDay.RunAsync(day, business.ToUtc(cutoffLocal));
    }
    else result = await endOfDay.RunAsync();
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

if (result.AlreadyDone)
{
    Console.WriteLine($"Business day {result.BusinessDate:yyyy-MM-dd} was already checked (run {result.CashNonCashRunId}). Nothing to do.");
    return 0;
}
Console.WriteLine($"END OF DAY run {result.CashNonCashRunId} for business day {result.BusinessDate:yyyy-MM-dd}: {result.LoanCount} loans"
    + (result.IsBaseline ? ", baseline (balances recorded, not checked)" : $", {result.AdviceCount} advice(s)"));
return result.AdviceCount == 0 ? 0 : 1;
