using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Sls.Application;
using Sls.Application.Billing;
using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

// Drives the website in headless Chrome against a throwaway LocalDB database (README, "How-to guides").
//   setup   create and migrate the database (SMOKE_DB), load sample data, grant the dev login every field
//   ui      move a loan to a new billing group, add the other loan, post a group payment, upload the bill template, set up the lender, add a message
//   bill    run the billing job for the sample loans
//   letters upload the repayment disclosure template, pick it for the lender, run the letter job, ask for one on the Loans page
//   eod     run today's end of day (Cash / Non-Cash report) and add a sample permission template
//   activity  sample staff changes and past-due loans, for the User Activity and Delinquent Loans pictures
//   a11y    the accessibility check: axe-core (WCAG 2.1 A and AA) on every page, every tab and every added row; add a page name (a11y loans) to scan only matching pages; exit code 1 if anything fails
//   shots   capture one picture per guide into docs/help/images
//   video   record a narrated, captioned walk-through of one page (video lenders), or every page that has a script (video all), into docs/help/videos
// The website must be running on http://localhost:5299 against the same database for ui, letters and shots.

var repo = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(repo, "ScholarshipLoanServicing.sln"))) repo = Path.GetDirectoryName(repo) ?? throw new InvalidOperationException("Run this from inside the repository.");
var cs = Environment.GetEnvironmentVariable("SMOKE_DB") ?? @"Server=(localdb)\MSSQLLocalDB;Database=Sls_UiCheck;Integrated Security=True;TrustServerCertificate=True;";
var outDir = Environment.GetEnvironmentVariable("SMOKE_OUT") ?? Path.Combine(Path.GetTempPath(), "sls-uicheck");
Directory.CreateDirectory(outDir);
Environment.SetEnvironmentVariable("SMOKE_IMAGES", Environment.GetEnvironmentVariable("SMOKE_IMAGES") ?? Path.Combine(repo, "docs", "help", "images"));
var sample = Path.Combine(repo, "docs", "samples", "InstallmentBillTemplate.pdf");
var login = $@"{Environment.UserDomainName}\{Environment.UserName}";
const string BaseUrl = "http://localhost:5299/";

ServiceProvider Services(ICurrentUser? user = null)
{
    var services = new ServiceCollection();
    services.AddLogging();
    if (user is not null) services.AddSingleton(user); // before AddSlsInfrastructure, which only adds its SYSTEM user when none is registered
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Security:SsnHmacKey"] = Convert.ToBase64String(new byte[32]),
        ["Business:TimeZone"] = "America/Chicago",
    }).Build());
    services.AddSlsInfrastructure(cs);
    services.AddSlsApplication();
    return services.BuildServiceProvider();
}

async Task Axe(IPage page, string name, string script)
{
    await page.EvaluateAsync(script);
    var result = await page.EvaluateAsync<System.Text.Json.JsonElement>(
        "async () => { const r = await axe.run(document, { runOnly: ['wcag2a','wcag2aa','wcag21a','wcag21aa'] }); return r.violations.map(v => v.id + ': ' + v.nodes.map(n => n.target.join(' ')).slice(0,3).join(' | ')); }");
    var list = result.EnumerateArray().Select(x => x.GetString()).ToList();
    Console.WriteLine($"axe {name}: {(list.Count == 0 ? "no violations" : string.Join("; ", list))}");
}

switch (args[0])
{
    case "setup":
    {
        await using var sp = Services();
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            await db.Database.MigrateAsync();
            await DevDataSeeder.SeedAsync(db, login);
            var user = await db.AppUsers.SingleAsync(u => u.AdLogin == login);
            var have = await db.UserFieldPermissions.Where(p => p.UserId == user.UserId).Select(p => p.EntityName + "." + p.FieldName).ToListAsync();
            foreach (var f in FieldCatalog.Entities.SelectMany(e => e.Fields).Where(f => !have.Contains(f.Entity + "." + f.Field)))
                db.UserFieldPermissions.Add(new UserFieldPermission { UserId = user.UserId, EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess });
            await db.SaveChangesAsync();
        }
        // The end of day's first run only records balances; taken before the loans are loaded, the "eod" step's report shows
        // the loads, payments and interest that follow (Cash / Non-Cash video).
        await using (var scope = sp.CreateAsyncScope())
        {
            var business = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>();
            var baseline = await scope.ServiceProvider.GetRequiredService<Sls.Application.Reporting.EndOfDayService>().RunAsync(business.Today.AddDays(-1), DateTime.UtcNow);
            Console.WriteLine($"end of day {baseline.BusinessDate}: {(baseline.AlreadyDone ? "already run" : baseline.IsBaseline ? "first run (balances recorded)" : "checked")}");
        }
        await using (var scope = sp.CreateAsyncScope())
        {
            var keys = scope.ServiceProvider.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Smoke " + Guid.NewGuid().ToString("N")[..6], "SMOKE"));
            // A second key, as a borrower portal would have, for the API Clients page (Q-101).
            var portal = "SMOKE borrower portal " + Guid.NewGuid().ToString("N")[..4];
            await keys.CreateAsync(portal, "SMOKE");
            await keys.SetAccessAsync(portal, new ApiAccessChange(LoadLoans: false, ViewAccounts: true, UpdateContact: true, UpdateAch: true));
            LoanLoadItem Loan(string id, decimal principal, decimal payment) => new()
            {
                SourceLoanId = id, LenderCode = DevDataSeeder.LenderCode, LoanTypeCode = "DEMOFIX", LoanOpenDate = new(2026, 10, 1),
                OriginalPrincipalAmount = principal, PrincipalBalance = principal, InterestStartDate = new(2026, 10, 1),
                PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = 12 },
                Borrower = new()
                {
                    FirstName = "Sam", MiddleInitial = "K", LastName = "Smoketest", DateOfBirth = new(1996, 1, 2), Ssn = "123456780",
                    Addresses = [new() { Line1 = "10 Elm St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                },
            };
            foreach (var loan in new[] { Loan("SMK-A", 1000m, 100m), Loan("SMK-B", 500m, 50m) })
            {
                var result = await scope.ServiceProvider.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest { BatchId = "SMOKE", Loans = [loan] }, client!.ApiClientId);
                foreach (var r in result.Results) Console.WriteLine($"{loan.SourceLoanId}: {r.Status} {r.LoanNumber} {string.Join("; ", r.Errors.Select(e => e.ToString()))}");
            }
        }
        break;
    }
    case "eod": // today's end of day (a Cash / Non-Cash report with the sample activity) and a sample permission template
    {
        await using var sp = Services();
        await using (var scope = sp.CreateAsyncScope())
        {
            var business = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>();
            var run = await scope.ServiceProvider.GetRequiredService<Sls.Application.Reporting.EndOfDayService>().RunAsync(business.Today, DateTime.UtcNow);
            Console.WriteLine($"end of day {run.BusinessDate}: {(run.AlreadyDone ? "already run" : run.IsBaseline ? "first run (balances recorded)" : $"checked {run.LoanCount} loans, {run.AdviceCount} advices")}");
        }
        await using (var scope = sp.CreateAsyncScope())
        {
            var admin = scope.ServiceProvider.GetRequiredService<Sls.Application.Security.UserAdminService>();
            if ((await admin.ListTemplatesAsync()).Count == 0)
            {
                var viewOnly = FieldCatalog.Entities.SelectMany(e => e.Fields).Where(f => f.MaxAccess != AccessLevels.None && f.Field != FieldCatalog.CreateField)
                    .ToDictionary(f => new FieldKey(f.Entity, f.Field), _ => AccessLevels.Inquiry);
                await admin.SaveTemplateAsync(null, "View only (sample)", "Sees every field, changes nothing. Made-up sample for the how-to videos.", viewOnly);
                Console.WriteLine("permission template View only (sample) added");
            }
        }
        break;
    }
    case "activity": // sample staff changes (email, payment term, a payment) and two past-due loans, for the User Activity and Delinquent Loans pictures
    {
        var step = new StepUser();
        await using var sp = Services(step);
        async Task<int> AddStaff(string adLogin, string name, params (string Entity, string Field, string Access)[] grants)
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            if (await db.AppUsers.SingleOrDefaultAsync(u => u.AdLogin == adLogin) is { } existing) return existing.UserId;
            var user = new AppUser { AdLogin = adLogin, DisplayName = name };
            user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        }
        var sam = await AddStaff(@"SAMPLE\sam", "Sam Servicer", (nameof(Person), nameof(Person.Email), AccessLevels.Update), (nameof(PaymentTerm), nameof(PaymentTerm.ExpectedPaymentAmount), AccessLevels.Update));
        var pat = await AddStaff(@"SAMPLE\pat", "Pat Payments", (nameof(Payment), FieldCatalog.CreateField, AccessLevels.Update));

        int loanA, loanB;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            loanA = await db.Loans.Where(l => l.SourceLoanId == "SMK-A").Select(l => l.LoanId).SingleAsync();
            loanB = await db.Loans.Where(l => l.SourceLoanId == "SMK-B").Select(l => l.LoanId).SingleAsync();
        }

        step.UserId = sam;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            var person = await db.LoanParties.Where(p => p.LoanId == loanA && p.Role == PartyRoles.Borrower).Select(p => p.Person).SingleAsync();
            person.Email = "new.address@example.org";
            var term = await db.PaymentTerms.Where(t => t.LoanId == loanB).OrderByDescending(t => t.PaymentTermId).FirstAsync();
            term.ExpectedPaymentAmount += 10m;
            await db.SaveChangesAsync();
        }

        step.UserId = pat;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            var rowVersion = await db.Loans.Where(l => l.LoanId == loanA).Select(l => l.RowVersion).SingleAsync();
            var business = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>();
            await scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.PaymentService>().PostAsync(loanA, rowVersion, 150m, business.Today, PaymentSources.Check);
        }

        // Past due, as the Phase 7 job will leave them: one 47 days late and called, one 12 days late and not yet contacted.
        step.UserId = AppUser.SystemUserId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            var today = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today;
            foreach (var (id, days, amount) in new[] { (loanA, 47, 300m), (loanB, 12, 125m) })
            {
                var loan = await db.Loans.SingleAsync(l => l.LoanId == id);
                (loan.DaysPastDue, loan.AmountPastDue, loan.DateOfFirstDelinquency) = (days, amount, today.AddDays(-days));
            }
            var typeCode = await db.Loans.Where(l => l.LoanId == loanA).Select(l => l.LoanTypeCode).SingleAsync();
            var callStep = new LoanProgramDelinquencyStep { LoanTypeCode = typeCode, DaysLate = 30, ActionCode = DelinquencyActionCodes.Call };
            db.Add(callStep);
            await db.SaveChangesAsync();
            db.LoanDelinquencyActions.Add(new LoanDelinquencyAction
            {
                LoanId = loanA, DelinquencyStepId = callStep.DelinquencyStepId, ActionCode = DelinquencyActionCodes.Call, DelinquencyDueDate = today.AddDays(-47),
                DaysLateWhenTriggered = 30, TriggeredDate = today.AddDays(-17), Status = DelinquencyActionStatuses.Done, CompletedDate = today.AddDays(-15), Outcome = "LEFT_MSG",
            });
            await db.SaveChangesAsync();
        }
        Console.WriteLine("activity: Sam Servicer changed an email and a payment term, Pat Payments posted a payment; two loans are past due");
        break;
    }
    case "fees": // the returned payment and skip tracing fees on the first sample loan, with a part-waived fee, for the Loans, Payments and Loan Programs videos
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == "DEMOFIX");
        (program.ReturnedPaymentFeeEnabled, program.ReturnedPaymentFeeAmount, program.SkipTraceFeeEnabled, program.SkipTraceFeeAmount) = (true, 25m, true, 30m);
        await db.SaveChangesAsync();
        var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == "SMK-A");
        if (await db.LoanFees.AnyAsync(f => f.LoanId == loan.LoanId)) { Console.WriteLine("fees: already added"); break; }
        var today = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today;
        var payments = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.PaymentService>();
        var paymentId = await payments.PostAsync(loan.LoanId, loan.RowVersion, 50m, today, PaymentSources.Check);
        var posted = await db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId);
        await payments.ReverseAsync(posted.PaymentId, posted.RowVersion, ReversalReasons.Returned, chargeReturnedFee: true);
        var fees = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.LoanFeeService>();
        await fees.ChargeSkipTraceAsync(loan.LoanId, "Mail returned, phone disconnected (sample).");
        var returned = await db.LoanFees.AsNoTracking().SingleAsync(f => f.LoanId == loan.LoanId && f.FeeTypeCode == LoanFeeTypes.Returned);
        await fees.WaiveAsync(returned.LoanFeeId, returned.RowVersion, 5m, "Borrower called and paid by money order (sample).");
        Console.WriteLine("fees: a returned payment with its fee, a skip tracing fee, and $5 waived, on loan SMK-A");
        break;
    }
    case "grouppay": // one payment to the first sample billing group, so the Payments video can show reversing a group payment
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var groupId = await db.BillingGroups.Where(g => g.Loans.Any(l => l.SourceLoanId == "SMK-A")).Select(g => g.BillingGroupId).FirstAsync();
        if (await db.GroupPayments.AnyAsync(g => g.BillingGroupId == groupId)) { Console.WriteLine("grouppay: already added"); break; }
        var today = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today;
        await scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BillingGroupService>().PostPaymentAsync(groupId, 60m, today, PaymentSources.Check, null);
        Console.WriteLine("grouppay: $60.00 posted to billing group " + groupId);
        break;
    }
    case "jobschedule": // the job schedule rows, a heartbeat that just ticked, and Letters turned off (so the page shows its warning), for the Job Schedule page and its picture
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        await scope.ServiceProvider.GetRequiredService<Sls.Application.JobRuns.JobScheduleService>().EnsureDefaultsAsync();
        var now = DateTime.UtcNow;
        if (await db.JobSchedulerStatuses.ExecuteUpdateAsync(u => u.SetProperty(s => s.LastTickAtUtc, now).SetProperty(s => s.LastTickMachine, "SAMPLE-SERVER")) == 0)
        {
            db.JobSchedulerStatuses.Add(new JobSchedulerStatus { Id = 1, LastTickAtUtc = now, LastTickMachine = "SAMPLE-SERVER" });
            await db.SaveChangesAsync();
        }
        await db.JobSchedules.Where(s => s.JobName == "Letters").ExecuteUpdateAsync(u => u.SetProperty(s => s.IsEnabled, false).SetProperty(s => s.NextDueUtc, (DateTime?)null));
        Console.WriteLine("jobschedule: rows ready, the heartbeat ticked now, Letters is off");
        break;
    }
    case "jobruns": // sample job runs (a warning and an error not reviewed, a reviewed warning, an OK run, a quiet run and a late job), for the Job Runs page and the status light
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        if (await db.JobRuns.AnyAsync(r => r.MachineName == "SAMPLE-SERVER")) { Console.WriteLine("jobruns: already added"); break; }
        void Run(string job, int code, TimeSpan ago, string summary, string? output, bool quiet = false, string? reviewNote = null, string? hook = null)
        {
            var started = DateTime.UtcNow - ago;
            db.JobRuns.Add(new JobRun
            {
                JobName = job, Target = "Test", MachineName = "SAMPLE-SERVER", StartedAtUtc = started, EndedAtUtc = started.AddSeconds(7), ExitCode = code, Severity = JobRunSeverities.FromExitCode(code),
                IsQuiet = quiet, Summary = summary, Output = output, HookOutput = hook,
                ReviewedAtUtc = reviewNote is null ? null : started.AddHours(3), ReviewedByUserId = reviewNote is null ? null : AppUser.SystemUserId, ReviewNote = reviewNote,
            });
        }
        Run("Accrual", 0, TimeSpan.FromHours(9), "INTEREST ACCRUAL through 2026-11-30: 3 loans, $12.47 charged", "INTEREST ACCRUAL through 2026-11-30: 3 loans, $12.47 charged\r\n  00000018  $4.21\r\n  00000026  $3.90\r\n  00000034  $4.36");
        Run("Delinquency", 1, TimeSpan.FromHours(8), "DELINQUENCY as of 2026-11-30: 2 loans failed",
            "DELINQUENCY as of 2026-11-30: 12 loans, 1 late fee charged\r\nFAILED 00000026: The borrower has no mailing address, so the late letter could not be made.\r\nFAILED 00000034: The borrower has no mailing address, so the late letter could not be made.");
        Run("Billing", 2, TimeSpan.FromHours(7), "Connection string 'Sls' is not configured.", "Connection string 'Sls' is not configured.");
        Run("Ach", 1, TimeSpan.FromHours(30), "ACH: 1 file built, 1 entry has a problem", "ACH: 1 file built\r\n  entry 00000018 has a problem: the loan was paid off before the debit could be posted.", reviewNote: "Paid off by phone; handled on ACH Exceptions.");
        Run("EndOfDay", 0, TimeSpan.FromMinutes(10), "Nothing to do", null, quiet: true);
        Run("Deferment", 0, TimeSpan.FromHours(60), "DEFERMENT run: nothing due", "DEFERMENT run: nothing due"); // two and a half days ago: a nightly job gone quiet, so late
        await db.SaveChangesAsync();
        Console.WriteLine("jobruns: 6 sample runs (one warning and one error not reviewed, one reviewed warning, one OK, one quiet, and a late job)");
        break;
    }
    case "forgiveness": // two sample forgiveness batches (one submitted, one only saved), for the Forgiveness pages' accessibility scan and pictures
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        // The program's forgiveness payment code: a code marked Forgiveness that doesn't move the due date (added on its own, so a database made before it existed gets it too).
        if (!await db.PaymentApplicationCodes.AnyAsync(c => c.ApplicationCode == "FORGIVE"))
            db.PaymentApplicationCodes.Add(new PaymentApplicationCode { ApplicationCode = "FORGIVE", Description = "Forgiveness (non-cash)", ApplicationMethod = ApplicationMethods.Standard, AdvancesDueDate = false, IsForgiveness = true });
        await db.SaveChangesAsync();
        if (await db.ForgivenessBatches.AnyAsync())
        {
            var existing = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == "DEMOFIX");
            existing.ForgivenessPaymentCode ??= "FORGIVE";
            await db.SaveChangesAsync();
            Console.WriteLine("forgiveness: already added");
            break;
        }
        var typeCode = await db.Loans.AsNoTracking().Where(l => l.SourceLoanId == "SMK-A").Select(l => l.LoanTypeCode).SingleAsync();
        var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == typeCode);
        (program.ForgivenessMethod, program.ForgivenessPaymentCode) = (ForgivenessMethods.Percent, "FORGIVE");
        await db.SaveChangesAsync();
        var batches = scope.ServiceProvider.GetRequiredService<Sls.Application.Reporting.ForgivenessBatchService>();
        var first = await batches.SaveFromQueryAsync(new(LoanTypeCode: typeCode, LoanStatus: LoanStatuses.Active), null, 10m, "Spring 2026 awards");
        await batches.SubmitAsync(first, (await batches.GetAsync(first))!.Batch.RowVersion);
        await batches.SaveFromQueryAsync(new(LoanTypeCode: typeCode, LoanStatus: LoanStatuses.Deferred), null, 5m, "Deferred loans");
        Console.WriteLine($"forgiveness: program {typeCode} forgives by percentage, one batch submitted and one saved");
        break;
    }
    case "ach": // sample ACH files, a returned debit for review, an unmatched return, notices of change and a refused file, for the ACH pages' accessibility scan and pictures
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<ISensitiveDataProtector>();
        var lender = await db.Lenders.SingleAsync(l => l.LenderCode == DevDataSeeder.LenderCode);
        if (await db.AchFiles.AnyAsync(f => f.LenderId == lender.LenderId)) { Console.WriteLine("ach: already added"); break; }
        var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == "SMK-A");
        var today = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today;

        AchFile File(string direction, string name, string status, int entries, decimal total, string? problem = null) => new()
        {
            LenderId = lender.LenderId, Direction = direction, FileName = name, FileIdModifier = direction == AchFileDirections.Origination ? "A" : null,
            EffectiveEntryDate = direction == AchFileDirections.Origination ? today : null, EntryCount = entries, TotalDebit = total,
            ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))).ToLowerInvariant(),
            Content = protector.Protect("sample"), Status = status, Problem = problem,
        };
        AchEntry Entry(AchFile file, string trace, decimal amount, string status, string? problem = null) => new()
        {
            AchFile = file, LoanId = loan.LoanId, TraceNumber = trace, EntryClass = AchEntryClasses.Ppd, TransactionCode = AchTransactionCodes.CheckingDebit, Amount = amount, Status = status, Problem = problem,
        };

        var built = File(AchFileDirections.Origination, $"{lender.LenderCode}_ACH_{today:yyyyMMdd}_A.ach", AchFileStatuses.Built, 3, 340m);
        var returned = Entry(built, "091000010000101", 125m, AchEntryStatuses.Returned);
        var chosen = Entry(built, "091000010000102", 100m, AchEntryStatuses.Problem, "The loan was paid off before the debit could be posted.");
        var waiting = Entry(built, "091000010000103", 115m, AchEntryStatuses.Built);
        var loaded = File(AchFileDirections.Return, $"{lender.LenderCode}_RETURN_{today:yyyyMMdd}.ach", AchFileStatuses.Loaded, 3, 125m);
        var refused = File(AchFileDirections.Return, "bad-bank-file.ach", AchFileStatuses.Rejected, 0, 0m, "The file control's debit total is wrong.");
        var failedWrite = File(AchFileDirections.Origination, $"{lender.LenderCode}_ACH_{today.AddDays(-1):yyyyMMdd}_A.ach", AchFileStatuses.Built, 0, 0m,
            "The file is saved but could not be written to the outbound folder: the network path was not found.");
        db.AddRange(built, returned, chosen, waiting, loaded, refused, failedWrite);
        await db.SaveChangesAsync();

        db.AchReturns.Add(new AchReturn
        {
            AchFileId = loaded.AchFileId, AchEntryId = returned.AchEntryId, OriginalTraceNumber = returned.TraceNumber, ReturnTraceNumber = "021000020000501", ReasonCode = "R10", Amount = 125m,
            RawRecords = protector.Protect("sample"), DuplicateKey = new string('a', 64), Disposition = AchReturnDispositions.Review, ReturnRuleAction = AchReturnActions.Review, ProcessedAtUtc = DateTime.UtcNow,
        });
        db.AchReturns.Add(new AchReturn
        {
            AchFileId = loaded.AchFileId, OriginalTraceNumber = "091000019999990", ReturnTraceNumber = "021000020000502", ReasonCode = "R01", Amount = 80m, RawRecords = protector.Protect("sample"),
            DuplicateKey = new string('b', 64), Disposition = AchReturnDispositions.Unmatched, ReturnRuleAction = AchReturnActions.Retry, Problem = "No debit Pegasus built has this trace number.", ProcessedAtUtc = DateTime.UtcNow,
        });
        foreach (var (code, key) in new[] { ("C01", 'c'), ("C07", 'd') })
            db.AchNotifications.Add(new AchNotificationOfChange
            {
                AchFileId = loaded.AchFileId, AchEntryId = waiting.AchEntryId, OriginalTraceNumber = waiting.TraceNumber, NoticeTraceNumber = "021000020000" + (key == 'c' ? "601" : "602"), ChangeCode = code,
                CorrectedData = protector.Protect("987654321"), RawRecords = protector.Protect("sample"), DuplicateKey = new string(key, 64), Status = AchNotificationStatuses.Pending,
            });
        await db.SaveChangesAsync();
        Console.WriteLine("ach: 3 sample files with 3 debits, 2 returns, 2 notices of change and 2 files with a problem");
        break;
    }
    case "achsettled": // run after "ach": the bank's settled amount typed in for the sample file's day ($5 less than net expected), for the Daily totals picture and scan
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        if (await db.AchSettlements.AnyAsync()) { Console.WriteLine("achsettled: already added"); break; }
        var file = await db.AchFiles.AsNoTracking().Where(f => f.Direction == AchFileDirections.Origination && f.EntryCount > 0 && f.EffectiveEntryDate != null).OrderByDescending(f => f.AchFileId).FirstOrDefaultAsync();
        if (file is null) { Console.WriteLine("achsettled: run the ach step first"); break; }
        db.AchSettlements.Add(new AchSettlement { LenderId = file.LenderId, EffectiveDate = file.EffectiveEntryDate!.Value, SettledAmount = file.TotalDebit - 125m - 5m });
        await db.SaveChangesAsync();
        Console.WriteLine("achsettled: 1 settled amount typed in");
        break;
    }
    case "achretry": // run after "ach": two returned debits on ACH Exceptions' retry list (one refused with a reason, one already asked for), for the accessibility scan
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var lender = await db.Lenders.SingleAsync(l => l.LenderCode == DevDataSeeder.LenderCode);
        if (await db.AchEntries.AnyAsync(e => e.RetryProblem != null || e.RetryRequestedDate != null)) { Console.WriteLine("achretry: already added"); break; }
        var built = await db.AchFiles.FirstOrDefaultAsync(f => f.LenderId == lender.LenderId && f.Direction == AchFileDirections.Origination && f.EntryCount > 0);
        var loaded = await db.AchFiles.FirstOrDefaultAsync(f => f.LenderId == lender.LenderId && f.Direction == AchFileDirections.Return && f.Status == AchFileStatuses.Loaded);
        if (built is null || loaded is null) { Console.WriteLine("achretry: run the ach step first"); break; }
        // A retry is offered only while the borrower is still on ACH, so the second sample borrower's billing group is put on ACH (made-up bank details).
        var groupId = (await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == "SMK-DEFERRED")).BillingGroupId!.Value;
        var group = await db.BillingGroups.SingleAsync(g => g.BillingGroupId == groupId);
        (group.PaymentMethod, group.AchRoutingNumber) = (PaymentMethods.Ach, "091000019");
        group.AchAccountNumber = scope.ServiceProvider.GetRequiredService<ISensitiveDataProtector>().Protect("000123456789");
        AchEntry Returned(string trace) => new()
        {
            AchFileId = built.AchFileId, BillingGroupId = groupId, TraceNumber = trace, EntryClass = AchEntryClasses.Ppd, TransactionCode = AchTransactionCodes.CheckingDebit, Amount = 90m, Status = AchEntryStatuses.Returned,
        };
        var refused = Returned("091000010000111");
        refused.RetryProblem = "Not sent: the borrower now owes less than the returned debit, and a retry must be for the same amount.";
        var asked = Returned("091000010000112");
        (asked.RetryRequestedDate, asked.RetryNote) = (DateOnly.FromDateTime(DateTime.Today), "Borrower says funds are in now");
        db.AddRange(refused, asked);
        await db.SaveChangesAsync();
        // Each returned debit has its bank return, as a real one does: the code (R01, whose rule says Retry) and the reversed payment.
        var protector = scope.ServiceProvider.GetRequiredService<ISensitiveDataProtector>();
        foreach (var (entry, key, traceTail) in new[] { (refused, 'e', "503"), (asked, 'f', "504") })
            db.AchReturns.Add(new AchReturn
            {
                AchFileId = loaded.AchFileId, AchEntryId = entry.AchEntryId, OriginalTraceNumber = entry.TraceNumber, ReturnTraceNumber = "021000020000" + traceTail, ReasonCode = "R01", Amount = entry.Amount,
                RawRecords = protector.Protect("sample"), DuplicateKey = new string(key, 64), Disposition = AchReturnDispositions.Reversed, ReturnRuleAction = AchReturnActions.Retry, ProcessedAtUtc = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
        Console.WriteLine("achretry: 2 returned debits for the retry list");
        break;
    }
    case "bill":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var due = await db.Loans.Where(l => l.SourceLoanId == "SMK-A").Select(l => l.NextPaymentDueDate!.Value).SingleAsync();
        var summary = await scope.ServiceProvider.GetRequiredService<BillingService>().RunAsync(due.AddDays(-21), dryRun: false);
        Console.WriteLine($"billed {summary.BilledDate}: {summary.Made.Count} made; problems: {string.Join(" | ", summary.Problems)}");
        foreach (var m in summary.Made)
            Console.WriteLine($"  bill {m.BillingStatementId} {m.AccountNumber} group {m.GroupNumber} loans {string.Join(",", m.LoanNumbers)} due {m.DueDate} total {m.TotalDue} {m.PrintStatus}");
        break;
    }
    case "scra": // a SCRA check for the sample borrower, and a made-up DMDC return saying they're on active duty (SCRA Checks page)
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var scra = scope.ServiceProvider.GetRequiredService<Sls.Application.Scra.ScraCheckService>();
        var made = await scra.MakeAsync();
        var file = await scra.RequestFileAsync(made.ScraCheckId, 1);
        // Echo each request line back as DMDC would: on active duty since 2026-10-15 (after the sample loans opened), made-up certificate.
        var returned = System.Text.Encoding.ASCII.GetString(file.Content).Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l != ScraFiles.EndOfFile)
            .Select(l => l[..99] + " YNN" + "00000000" + "1" + "9" + DateTime.Today.ToString("yyyyMMdd") + "20261015" + "00000000" + "00000000"
                + "AR" + "  " + l[99..119] + "SAMPLE000000001")
            .Append(ScraFiles.EndOfFile);
        var loaded = await scra.LoadReturnAsync(made.ScraCheckId, new MemoryStream(System.Text.Encoding.ASCII.GetBytes(string.Join("\r\n", returned))));
        Console.WriteLine($"SCRA check {made.ScraCheckId}: {made.PersonCount} sent, {loaded.Saved} returned, {loaded.Military} military");
        break;
    }
    case "look": // look <path> <file.png>: a full-page picture of one page, for checking it by eye
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        await page.GotoAsync(BaseUrl + args[1]);
        await page.Locator("h1, article").First.WaitForAsync(new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1500);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, args[2]), FullPage = true });
        Console.WriteLine(Path.Combine(outDir, args[2]));
        break;
    }
    case "shots":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var loan = await db.Loans.Include(l => l.Parties).SingleAsync(l => l.SourceLoanId == "SMK-A");
        await Shots.RunAsync(BaseUrl, Environment.GetEnvironmentVariable("SMOKE_IMAGES")!, loan.Parties.First(p => p.Role == PartyRoles.Borrower).PersonId,
            loan.LoanId, loan.BillingGroupId ?? 0, loan.LoanNumber, args.Length > 1 ? args[1] : null);
        break;
    }
    case "video": // video lenders: a captioned "what you can do on this screen" recording
        await Video.RunAsync(BaseUrl, outDir, Environment.GetEnvironmentVariable("SMOKE_VIDEOS") ?? Path.Combine(repo, "docs", "help", "videos"), args.Length > 1 ? args[1] : "lenders");
        break;
    case "a11y": // the accessibility check: axe-core on every page, tab and added row (README, "Accessibility check"); exit code 1 if anything fails
    {
        await using var sp = Services();
        await Accessibility.PrepareAsync(sp);
        Environment.ExitCode = await Accessibility.RunAsync(repo, BaseUrl, outDir, sp, args.Length > 1 ? args[1] : null);
        break;
    }
    case "remake":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var bill = await db.BillingStatements.AsNoTracking().Where(b => b.PrintStatus != BillPrintStatuses.Replaced).OrderByDescending(b => b.BillingStatementId).FirstAsync();
        var id = await scope.ServiceProvider.GetRequiredService<BillingService>().RemakeAsync(bill.BillingStatementId, bill.RowVersion);
        var pdf = await db.BillingStatements.Where(b => b.BillingStatementId == id).Select(b => b.PdfContent).SingleAsync();
        await File.WriteAllBytesAsync(Path.Combine(outDir, "remade-bill.pdf"), pdf);
        Console.WriteLine($"re-made {bill.BillingStatementId} as {id}");
        break;
    }
    case "ui":
    {
        var loanA = args[1];
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 }, AcceptDownloads = true });
        var errors = new List<string>();
        page.Console += (_, m) => { if (m.Type == "error") errors.Add(m.Text); };
        var axe = await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js");
        async Task Go(string path) { await page.GotoAsync(BaseUrl + path); await page.Locator("h1").WaitForAsync(new() { Timeout = 30000 }); await page.WaitForTimeoutAsync(1500); }
        async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, name + ".png"), FullPage = true });
        async Task Step(string name, Func<Task> action)
        {
            try { await action(); Console.WriteLine($"OK   {name}"); }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {name}: {ex.Message.Split('\n')[0]}");
                await Shot("fail-" + name.Replace(' ', '-'));
                Console.WriteLine("     page says: " + string.Join(" / ", await page.Locator(".notice, .error, [role=alert], .warn").AllInnerTextsAsync()));
                throw;
            }
        }

        var skip = args.Length > 2 && args[2] == "from-lender";
        var groupId = "";
        if (!skip) await Step("start billing group", async () =>
        {
            await Go("billing-groups");
            var number = page.Locator("label:has-text('Loan number') input").Last;
            await number.FillAsync(loanA);
            await number.PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Move to a new group" }).ClickAsync(); // both sample loans start in group 50 (Q-106)
            var heading = page.GetByRole(AriaRole.Heading, new() { NameRegex = new Regex(@"^Billing group \d+") });
            await heading.WaitForAsync();
            groupId = Regex.Match(await heading.InnerTextAsync(), @"\d+").Value;
        });
        if (!skip) await Step("add second loan", async () =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Move here", Exact = true }).First.ClickAsync();
            await page.GetByText("Loan added to the group.").WaitForAsync();
            // The payments page takes the group's internal id, which is in the link on this page.
            groupId = Regex.Match(await page.GetByRole(AriaRole.Link, new() { Name = "Post a payment to this group" }).GetAttributeAsync("href") ?? "", @"\d+$").Value;
            await Shot("1-billing-group");
            await Axe(page, "billing groups", axe);
        });
        if (!skip) await Step("preview group payment", async () =>
        {
            await Go($"payments/group/{groupId}");
            var amount = page.Locator("input[type=number][step='0.01']").First;
            await amount.FillAsync("100");
            await amount.PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Show the split" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Post group payment" }).WaitForAsync();
            Console.WriteLine("     preview: " + string.Join(" || ", await page.Locator("table.grid").Nth(1).Locator("tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            await Shot("2-group-payment-preview");
            await Axe(page, "payments (group)", axe);
        });
        if (!skip) await Step("post group payment", async () =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Post group payment" }).ClickAsync();
            await page.GetByText("Group payment of $100.00 posted").WaitForAsync();
            Console.WriteLine("     group payments: " + string.Join(" || ", await page.Locator("table.grid").Last.Locator("tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            await Shot("3-group-payment-posted");
        });
        if (!skip) await Step("upload bill template", async () =>
        {
            await Go("bill-templates");
            await page.GetByLabel("Template code").FillAsync("STANDARD");
            await page.GetByLabel("Template code").PressAsync("Tab");
            await page.Locator("input[type=file]").SetInputFilesAsync(sample);
            await page.WaitForTimeoutAsync(1500);
            await page.GetByRole(AriaRole.Button, new() { Name = "Upload" }).ClickAsync();
            await page.GetByText("template STANDARD saved.").WaitForAsync();
            await Shot("4-bill-templates");
            await Axe(page, "bill templates", axe);
        });
        await Step("lender billing tab", async () =>
        {
            await Go("lenders");
            await page.Locator("table.grid tbody button.link").First.ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Billing" }).ClickAsync();
            await page.WaitForTimeoutAsync(1500);
            async Task Fill(string label, string value) { var f = page.Locator($"section.wide label:has-text('{label}') input").First; await f.FillAsync(value); await f.PressAsync("Tab"); }
            await Fill("Address line 1", "PO Box 4471");
            await Fill("City", "Austin");
            await Fill("State / province", "TX");
            await Fill("Postal code", "78711");
            await Fill("Website", "https://www.example.org");
            Console.WriteLine("     template options: " + string.Join(", ", await page.Locator("section.wide label:has-text('Bill template') select option").AllInnerTextsAsync()));
            await page.Locator("section.wide label:has-text('Bill template') select").SelectOptionAsync("STANDARD");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await page.GetByText("Lender saved.").WaitForAsync();
            await Shot("5-lender-billing");
            await Axe(page, "lender billing tab", axe);
        });
        await Step("add bill message", async () =>
        {
            await Go("bill-messages");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a message" }).ClickAsync();
            await page.Locator("section.wide select").First.SelectOptionAsync(new SelectOptionValue { Index = 1 });
            await page.Locator("section.wide select").First.PressAsync("Tab");
            await page.GetByLabel("Title").FillAsync("Thank you");
            await page.GetByLabel("Title").PressAsync("Tab");
            await page.Locator("textarea").FillAsync("Thank you for your payments. Call us if your address changes.");
            await page.Locator("textarea").PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add message" }).ClickAsync();
            await page.GetByText("Message added.").WaitForAsync();
            await Shot("6-bill-messages");
            await Axe(page, "bill messages", axe);
        });
        Console.WriteLine("group " + groupId + "; console errors: " + (errors.Count == 0 ? "none" : string.Join(" | ", errors)));
        break;
    }
    case "letters":
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 }, AcceptDownloads = true });
        var errors = new List<string>();
        page.Console += (_, m) => { if (m.Type == "error") errors.Add(m.Text); };
        var axe = await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js");
        async Task Go(string path) { await page.GotoAsync(BaseUrl + path); await page.Locator("h1").WaitForAsync(new() { Timeout = 30000 }); await page.WaitForTimeoutAsync(1500); }
        async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, name + ".png"), FullPage = true });
        async Task Step(string name, Func<Task> action)
        {
            try { await action(); Console.WriteLine($"OK   {name}"); }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {name}: {ex.Message.Split('\n')[0]}");
                await Shot("fail-" + name.Replace(' ', '-'));
                Console.WriteLine("     page says: " + string.Join(" / ", await page.Locator(".notice, .error, [role=alert], .warn").AllInnerTextsAsync()));
                throw;
            }
        }
        var disclosureSample = Path.Combine(repo, "docs", "samples", "LoanConversionToRepayTemplate.pdf");

        await Step("upload disclosure template", async () =>
        {
            await Go("bill-templates");
            await page.Locator("label:has-text('Used for') select").SelectOptionAsync("RepaymentDisclosure");
            await page.GetByLabel("Template code").FillAsync("REPAYDISC");
            await page.GetByLabel("Template code").PressAsync("Tab");
            await page.Locator("input[type=file]").SetInputFilesAsync(disclosureSample);
            await page.WaitForTimeoutAsync(1500);
            await page.GetByRole(AriaRole.Button, new() { Name = "Upload" }).ClickAsync();
            await page.GetByText("Repayment disclosure template REPAYDISC saved.").WaitForAsync();
            Console.WriteLine("     templates: " + string.Join(" || ", await page.Locator("table.grid tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            await Shot("8-letter-templates");
            await Axe(page, "bill and letter templates", axe);
        });
        await Step("program disclosure template and text", async () =>
        {
            await Go("loan-programs");
            await page.Locator("table.grid tbody button.link").First.ClickAsync();
            await page.WaitForTimeoutAsync(1500);
            var select = page.Locator("label:has-text('Repayment disclosure template') select");
            Console.WriteLine("     disclosure options: " + string.Join(", ", await select.Locator("option").AllInnerTextsAsync()));
            await select.SelectOptionAsync("REPAYDISC");
            var terms = page.Locator("label:has-text('Additional repayment terms') textarea");
            await terms.FillAsync("You may pay ahead at any time without penalty.");
            await terms.PressAsync("Tab");
            var notices = page.Locator("label:has-text('Additional loan information') textarea");
            await notices.FillAsync("Questions about your loan? Call the number below.");
            await notices.PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await page.GetByText("saved").First.WaitForAsync();
            await Shot("10-program-disclosure");
            await Axe(page, "loan programs", axe);
        });
        await Step("run the letter job", async () =>
        {
            await using var sp = Services();
            await using var scope = sp.CreateAsyncScope();
            var summary = await scope.ServiceProvider.GetRequiredService<Sls.Application.Letters.DisclosureService>()
                .RunAsync(scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today, dryRun: false);
            foreach (var m in summary.Made)
                Console.WriteLine($"     made RD {m.RepaymentDisclosureId} {m.Reason} {m.AccountNumber} group {m.GroupNumber} loans {string.Join(",", m.LoanNumbers)} financed {m.AmountFinanced} APR {m.AnnualPercentageRate} {m.Status}");
            foreach (var p in summary.Problems) Console.WriteLine("     problem: " + p);
            if (summary.Made.Count == 0) throw new InvalidOperationException("nothing made");
        });
        var loanNumber = "";
        await Step("ask on the loans page", async () =>
        {
            await using var sp = Services();
            await using var scope = sp.CreateAsyncScope();
            var loan = await scope.ServiceProvider.GetRequiredService<SlsDbContext>().Loans.SingleAsync(l => l.SourceLoanId == "SMK-A");
            loanNumber = loan.LoanNumber;
            await Go($"loans/{loan.LoanId}");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Payment terms" }).ClickAsync();
            await page.WaitForTimeoutAsync(1500);
            await page.GetByRole(AriaRole.Button, new() { Name = "Ask for a repayment disclosure" }).ClickAsync();
            await page.GetByText("Asked for. Tonight's letter run").WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ask for a repayment disclosure" }).ClickAsync();
            await page.GetByText("has already been asked for").WaitForAsync();
            await Shot("11-loan-ask-disclosure");
            await Axe(page, "loans payment terms tab", axe);
        });
        await Step("repayment disclosures page", async () =>
        {
            await Go($"repayment-disclosures?loan={loanNumber}");
            await page.Locator("table.grid tbody tr").First.WaitForAsync();
            Console.WriteLine("     rows: " + string.Join(" || ", await page.Locator("table.grid tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "PDF" }).First.ClickAsync());
            await download.SaveAsAsync(Path.Combine(outDir, "downloaded-disclosure.pdf"));
            Console.WriteLine("     downloaded " + download.SuggestedFilename);
            await Axe(page, "repayment disclosures", axe);
            await page.GetByRole(AriaRole.Button, new() { Name = "Mark printed" }).First.ClickAsync();
            await page.GetByText("marked printed").WaitForAsync();
            await Shot("12-repayment-disclosures");
        });
        Console.WriteLine("console errors: " + (errors.Count == 0 ? "none" : string.Join(" | ", errors)));
        break;
    }
    case "terms": // terms [width]: a new term row on the Loans page and Payment Terms page, and a reversed payment, at a screen width
    {
        var width = args.Length > 1 ? int.Parse(args[1]) : 1280;
        await using var sp = Services();
        int loanId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == "SMK-B");
            loanId = loan.LoanId;
            var payments = scope.ServiceProvider.GetRequiredService<Sls.Application.Servicing.PaymentService>();
            if (!await db.Payments.AnyAsync(p => p.LoanId == loanId && p.IsReversed))
            {
                var id = await payments.PostAsync(loanId, loan.RowVersion, 20m, new DateOnly(2026, 11, 2), PaymentSources.Check);
                var posted = await db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == id);
                await payments.ReverseAsync(id, posted.RowVersion);
            }
        }
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = width, Height = 900 } });
        async Task Go(string path) { await page.GotoAsync(BaseUrl + path); await page.Locator("h1").WaitForAsync(new() { Timeout = 30000 }); await page.WaitForTimeoutAsync(1500); }
        async Task CheckVisible(string where)
        {
            var check = page.GetByRole(AriaRole.Button, new() { Name = "Check", Exact = true }).First; // the new row is at the top
            var scrolls = await page.EvaluateAsync<bool>("() => [...document.querySelectorAll('.table-scroll')].some(d => d.scrollWidth > d.clientWidth + 1)");
            Console.WriteLine($"{where}: table needs sideways scrolling: {(scrolls ? "YES" : "no")}");
            var box = await check.BoundingBoxAsync();
            Console.WriteLine($"{where}: Check button at x {box?.X:0}–{box?.X + box?.Width:0} of {width}: {(box is { } b && b.X + b.Width <= width ? "on screen" : "OFF SCREEN")}");
        }
        await Go($"loans/{loanId}");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Payment terms" }).ClickAsync();
        await page.WaitForTimeoutAsync(1500);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a payment term" }).ClickAsync();
        await page.WaitForTimeoutAsync(800);
        await CheckVisible("loans page");
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, $"terms-loans-{width}.png") });
        await page.GetByRole(AriaRole.Tab, new() { Name = "Payments" }).ClickAsync();
        await page.WaitForTimeoutAsync(1000);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, $"loan-payments-{width}.png") });
        await Go($"payment-terms/{loanId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a payment term" }).ClickAsync();
        await page.WaitForTimeoutAsync(800);
        await CheckVisible("payment terms page");
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, $"terms-page-{width}.png") });
        await Go($"payments/{loanId}");
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, $"payments-{width}.png"), FullPage = true });
        Console.WriteLine("pictures in " + outDir);
        break;
    }
    case "mdpdf": // mdpdf <file.md> <file.pdf>: a Markdown document as a PDF to hand to someone outside (a standalone copy: links to other files become plain text)
    {
        var markdown = await File.ReadAllTextAsync(args[1]);
        var pipelineBuilder = new Markdig.MarkdownPipelineBuilder();
        Markdig.MarkdownExtensions.UsePipeTables(pipelineBuilder);
        Markdig.MarkdownExtensions.UseAutoIdentifiers(pipelineBuilder);
        var pipeline = pipelineBuilder.Build();
        var body = Markdig.Markdown.ToHtml(markdown, pipeline);
        body = Regex.Replace(body, "<a href=\"(?!https?:|#|mailto:)[^\"]*\">(.*?)</a>", "$1", RegexOptions.Singleline); // the other files aren't in the PDF
        var title = Regex.Match(markdown, @"^#\s+(.+)$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : Path.GetFileNameWithoutExtension(args[1]);
        var html = $$"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><title>{{System.Net.WebUtility.HtmlEncode(title)}}</title>
            <style>
              body { font-family: "Segoe UI", Arial, sans-serif; font-size: 10.5pt; line-height: 1.45; color: #1a1a1a; }
              h1 { font-size: 20pt; margin: 0 0 .4em; } h2 { font-size: 14pt; margin: 1.4em 0 .4em; border-bottom: 1px solid #bbb; padding-bottom: .15em; }
              h3 { font-size: 11.5pt; margin: 1.1em 0 .3em; } h1, h2, h3 { page-break-after: avoid; }
              table { border-collapse: collapse; width: 100%; margin: .6em 0; font-size: 9.5pt; page-break-inside: auto; }
              tr { page-break-inside: avoid; } th, td { border: 1px solid #999; padding: 4px 6px; vertical-align: top; text-align: left; } th { background: #eee; }
              pre { background: #f5f5f5; border: 1px solid #ddd; padding: 8px 10px; font-size: 8.5pt; line-height: 1.35; white-space: pre-wrap; word-break: break-word; page-break-inside: avoid; }
              code { font-family: Consolas, "Cascadia Mono", "Courier New", monospace; font-size: 9pt; } pre code { font-size: inherit; }
              hr { border: 0; border-top: 1px solid #bbb; margin: 1.2em 0; } a { color: #1a4f9c; }
            </style></head><body>{{body}}</body></html>
            """;
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 662, Height = 900 } }); // the text width of a Letter page with these margins
        await page.SetContentAsync(html);
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        if (args.Length > 3) await page.ScreenshotAsync(new() { Path = args[3], FullPage = true }); // an optional picture of the layout, to look at
        await page.PdfAsync(new()
        {
            Path = args[2], Format = "Letter", PrintBackground = true, DisplayHeaderFooter = true,
            HeaderTemplate = "<span></span>",
            FooterTemplate = $"<div style=\"font-size:8px;width:100%;text-align:center;color:#666\">{System.Net.WebUtility.HtmlEncode(title)} &middot; page <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span></div>",
            Margin = new() { Top = "0.7in", Bottom = "0.8in", Left = "0.8in", Right = "0.8in" },
        });
        Console.WriteLine(args[2]);
        break;
    }
    case "fit": // fit <page path> [width...]: does the page's table need sideways scrolling at each screen width? (default 1366 1280 1024), with a picture of each
    {
        var path = args.Length > 1 ? args[1] : "ach-return-rules";
        var widths = args.Length > 2 ? args.Skip(2).Select(int.Parse).ToArray() : [1366, 1280, 1024];
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        foreach (var width in widths)
        {
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = width, Height = 900 } });
            await page.GotoAsync(BaseUrl + path);
            await page.Locator("h1").WaitForAsync(new() { Timeout = 30000 });
            await page.WaitForTimeoutAsync(1500);
            var scrolls = await page.EvaluateAsync<string>("() => [...document.querySelectorAll('.table-scroll')].map(d => d.scrollWidth + ' wide in ' + d.clientWidth).filter((s, i) => { const d = document.querySelectorAll('.table-scroll')[i]; return d.scrollWidth > d.clientWidth + 1; }).join('; ')");
            Console.WriteLine($"{path} at {width}: {(scrolls.Length == 0 ? "fits, no sideways scrolling" : "NEEDS SIDEWAYS SCROLLING (" + scrolls + ")")}");
            var shot = Path.Combine(outDir, $"fit-{path.Replace('/', '-').Replace('?', '-')}-{width}.png");
            await page.ScreenshotAsync(new() { Path = shot, FullPage = true });
            await page.CloseAsync();
        }
        Console.WriteLine("pictures in " + outDir);
        break;
    }
    case "ui2":
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 }, AcceptDownloads = true });
        await page.GotoAsync(BaseUrl + $"billing-statements?loan={args[1]}");
        await page.Locator("table.grid tbody tr").First.WaitForAsync(new() { Timeout = 30000 });
        Console.WriteLine("bills: " + string.Join(" || ", await page.Locator("table.grid tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "PDF" }).First.ClickAsync());
        await download.SaveAsAsync(Path.Combine(outDir, "downloaded-bill.pdf"));
        Console.WriteLine("downloaded " + download.SuggestedFilename);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, "7-billing-statements.png"), FullPage = true });
        var axe = await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js");
        await Axe(page, "billing statements", axe);
        await page.GetByRole(AriaRole.Button, new() { Name = "Mark printed" }).First.ClickAsync();
        await page.GetByText("marked printed").WaitForAsync();
        Console.WriteLine("marked printed ok");
        break;
    }
}
