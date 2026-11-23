using Microsoft.EntityFrameworkCore;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Api;

/// <summary>
/// Three made-up loans that show off the newest features on a test copy: one behind on its payments, one deferred, and one with a returned payment fee
/// and a skip tracing fee (README, "Sample loans"). Loaded through the real services, so the loans have terms, journal rows and timeline events like any other,
/// and saved with this tool's own keys (it must be run with the same SsnHmacKey and key ring certificate as the site). Safe to run again: a loan already there is left alone.
/// It also adds the INSCHOOL and FORBEAR deferment types for the demo program, and switches on its returned payment and skip tracing fees ($25 and $30).
/// Everything is fictional: SSNs are 999-00-xxxx, which are never issued.
/// </summary>
public static class DemoScenarios
{
    private const string ClientName = "Demo scenarios";
    private const string AgencyCode = "SAMPLE";

    public static async Task<List<string>> LoadAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var report = new List<string>();
        var db = services.GetRequiredService<SlsDbContext>();
        var today = services.GetRequiredService<BusinessClock>().Today;

        // Deferment types and the demo program's settings.
        foreach (var (code, text, special) in new[] { ("INSCHOOL", "In school", false), ("FORBEAR", "Forbearance", true) })
        {
            if (!await db.DefermentTypes.AnyAsync(t => t.DefermentTypeCode == code, ct))
            {
                db.DefermentTypes.Add(new DefermentType { DefermentTypeCode = code, Description = text, RequiresSpecialPermission = special, PendingTermsDaysBefore = 30 });
                report.Add($"deferment type {code} added");
            }
            if (!await db.LoanProgramDefermentTypes.AnyAsync(a => a.LoanTypeCode == "DEMOFIX" && a.DefermentTypeCode == code, ct))
                db.LoanProgramDefermentTypes.Add(new LoanProgramDefermentType { LoanTypeCode = "DEMOFIX", DefermentTypeCode = code });
        }
        var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == "DEMOFIX", ct);
        if (!program.ReturnedPaymentFeeEnabled || !program.SkipTraceFeeEnabled)
        {
            (program.ReturnedPaymentFeeEnabled, program.ReturnedPaymentFeeAmount, program.SkipTraceFeeEnabled, program.SkipTraceFeeAmount) = (true, 25m, true, 30m);
            report.Add("DEMOFIX: returned payment fee $25 and skip tracing fee $30 switched on");
        }
        await db.SaveChangesAsync(ct);

        // Made-up NACHA settings for the demo lender, so the nightly ACH job can build a file for it (the routing numbers only have to pass the check digit; nothing is ever sent).
        var lender = await db.Lenders.SingleAsync(l => l.LenderCode == DevDataSeeder.LenderCode, ct);
        if (lender.AchImmediateDestination is null)
        {
            (lender.AchImmediateDestination, lender.AchImmediateDestinationName, lender.AchImmediateOrigin, lender.AchImmediateOriginName) = ("091000019", "DEMO BANK", "1999999999", "DEMO LENDER");
            (lender.AchOriginatingDfiId, lender.AchCompanyName, lender.AchCompanyId, lender.AchCompanyEntryDescription) = ("09100001", "DEMO LENDER", "1999999999", "LOAN PYMT");
            await db.SaveChangesAsync(ct);
            report.Add("DEMO lender: made-up NACHA settings added");
        }

        // An API client of its own, made the first time.
        var clients = services.GetRequiredService<ApiClientService>();
        var clientId = await db.ApiClients.Where(c => c.Name == ClientName && c.IsActive).Select(c => (int?)c.ApiClientId).FirstOrDefaultAsync(ct);
        if (clientId is null)
            clientId = (await clients.AuthenticateAsync(await clients.CreateAsync(ClientName, AgencyCode, ct), ct))!.ApiClientId;

        LoanLoadItem Loan(string id, DateOnly open, decimal principal, decimal payment, string first, string last, string ssn, string line1) => new()
        {
            SourceLoanId = id, SourceAccountNumber = id, LenderCode = DevDataSeeder.LenderCode, LoanTypeCode = "DEMOFIX", LoanOpenDate = open, InterestStartDate = open,
            OriginalPrincipalAmount = principal, PrincipalBalance = principal, PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = 12 },
            Borrower = new()
            {
                FirstName = first, LastName = last, DateOfBirth = new(1998, 5, 17), Ssn = ssn, Email = $"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}@example.com",
                Addresses = [new() { Type = "MAILING", Line1 = line1, City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                Phones = [new() { Number = "+15125550177", Type = "M" }],
            },
        };

        var wanted = new[]
        {
            Loan("DEMO-LATE", today.AddDays(-100), 3000m, 300m, "Lena", "Latepayer", "999009001", "41 Behind Blvd"),
            Loan("DEMO-DEFER", today.AddDays(-100), 2000m, 200m, "Dana", "Deferred", "999009002", "42 Pause Ave"),
            Loan("DEMO-FEES", today.AddDays(-75), 1500m, 150m, "Finn", "Feesample", "999009003", "43 Returned Ct"),
            Loan("DEMO-ACH", today.AddDays(-20), 2400m, 200m, "Alan", "Autodebit", "999009004", "44 Autopay Way"),
            Loan("DEMO-ACH-NOW", today.AddDays(-29), 1800m, 150m, "Nora", "Nowdue", "999009005", "45 Soon Street"), // (loaded 2026-11-20: its due date came before it could be billed, so it has no bill)
            Loan("DEMO-ACH-SOON", today.AddDays(-28), 1650m, 140m, "Sam", "Soondue", "999009006", "46 Nextweek Lane"), // first payment due two days after loading: billed and built the next night
        };
        foreach (var loan in wanted)
        {
            if (await db.Loans.AnyAsync(l => l.SourceLoanId == loan.SourceLoanId, ct)) { report.Add($"{loan.SourceLoanId}: already there"); continue; }
            var result = await services.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest { BatchId = "DEMO-SCENARIOS", Loans = [loan] }, clientId.Value, ct);
            var r = result.Results[0];
            report.Add($"{loan.SourceLoanId}: {r.Status} loan {r.LoanNumber} {string.Join("; ", r.Errors.Select(e => $"{e.Field}: {e.Message}"))}");
        }

        // The ACH loan: signed up for ACH (a checking account with made-up numbers). Its bill, and then its debit file, come from the nightly jobs.
        foreach (var achId in new[] { "DEMO-ACH", "DEMO-ACH-NOW", "DEMO-ACH-SOON" })
        {
            var achLoan = await db.Loans.AsNoTracking().SingleOrDefaultAsync(l => l.SourceLoanId == achId, ct);
            if (achLoan is not { PaymentMethod: PaymentMethods.PaperBill }) continue;
            await services.GetRequiredService<LoanService>().SignUpAchAsync(achLoan.LoanId, achLoan.RowVersion, "021000021", "000123456789", BankAccountTypes.Checking, ct);
            var signed = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == achLoan.LoanId, ct);
            report.Add($"{achId}: on ACH (checking); next payment due {signed.NextPaymentDueDate:yyyy-MM-dd}, so its bill is made 21 days before and its debit file the banking day before the debit date");
        }

        // The deferred loan: it pays its first installment, then goes back to school (a loan can't be deferred before one payment has come due).
        var deferred = await db.Loans.AsNoTracking().SingleOrDefaultAsync(l => l.SourceLoanId == "DEMO-DEFER", ct);
        if (deferred is { LoanStatus: LoanStatuses.Active } && !await db.LoanDeferments.AnyAsync(d => d.LoanId == deferred.LoanId, ct))
        {
            var payments = services.GetRequiredService<PaymentService>();
            if (deferred.NextPaymentDueDate is { } firstDue && firstDue <= today && !await db.Payments.AnyAsync(p => p.LoanId == deferred.LoanId, ct))
            {
                await payments.PostAsync(deferred.LoanId, deferred.RowVersion, 200m, firstDue, PaymentSources.Check);
                deferred = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == deferred.LoanId, ct);
            }
            await services.GetRequiredService<DefermentService>().GrantAsync(deferred.LoanId, deferred.RowVersion, "INSCHOOL", today.AddDays(90), "Back in school full time (sample).", ct: ct);
            report.Add("DEMO-DEFER: paid its first installment, then deferred in school for 90 days");
        }

        // The loan with fees: a payment that came back, with the returned payment fee, and a skip tracing fee.
        var feeLoan = await db.Loans.AsNoTracking().SingleOrDefaultAsync(l => l.SourceLoanId == "DEMO-FEES", ct);
        if (feeLoan is not null && !await db.LoanFees.AnyAsync(f => f.LoanId == feeLoan.LoanId, ct))
        {
            var payments = services.GetRequiredService<PaymentService>();
            var paymentId = await payments.PostAsync(feeLoan.LoanId, feeLoan.RowVersion, 150m, today.AddDays(-30), PaymentSources.Check);
            var posted = await db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId, ct);
            await payments.ReverseAsync(posted.PaymentId, posted.RowVersion, ReversalReasons.Returned, chargeReturnedFee: true, ct: ct);
            await services.GetRequiredService<LoanFeeService>().ChargeSkipTraceAsync(feeLoan.LoanId, "Mail returned, phone disconnected (sample).", ct);
            report.Add("DEMO-FEES: a returned payment with its fee, and a skip tracing fee");
        }
        return report;
    }
}
