using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

/// <summary>
/// Makes a made-up bank return file for a debit Pegasus built, so a demo can show the whole ACH loop without a bank: build the file, drop this one in the inbound
/// folder, and watch the pickup job reverse the payment (README, "Demo loans on UAT"). It is only for a test copy: the file holds the demo account number in plain text.
/// </summary>
public static class DemoReturnFile
{
    public static async Task<string> MakeAsync(IServiceProvider services, string traceNumber, string code, string folder, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<SlsDbContext>();
        var protector = services.GetRequiredService<ISensitiveDataProtector>();
        var business = services.GetRequiredService<BusinessClock>();
        var entry = await db.AchEntries.AsNoTracking().Include(e => e.AchFile).ThenInclude(f => f.Lender).SingleOrDefaultAsync(e => e.TraceNumber == traceNumber, ct)
            ?? throw new InvalidOperationException($"No debit Pegasus built has trace number {traceNumber}.");
        var lender = entry.AchFile.Lender;

        string routing, account, identification;
        if (entry.BillingGroupId is { } groupId)
        {
            var group = await db.BillingGroups.AsNoTracking().Include(g => g.Person).SingleAsync(g => g.BillingGroupId == groupId, ct);
            (routing, account, identification) = (group.AchRoutingNumber!, protector.Unprotect(group.AchAccountNumber!), $"{group.Person.AccountNumber}G{group.GroupNumber}");
        }
        else
        {
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == entry.LoanId, ct);
            (routing, account, identification) = (loan.AchRoutingNumber!, protector.Unprotect(loan.AchAccountNumber!), loan.LoanNumber);
        }
        var name = entry.BillingStatementId is { } billId
            ? await db.BillingStatements.AsNoTracking().Where(b => b.BillingStatementId == billId).Select(b => b.Person.FirstName + " " + b.Person.LastName).SingleAsync(ct)
            : "BORROWER";

        // The return's own trace number: the bank's ODFI ID and a number nobody has used (the high end, so it can't clash with ours).
        var returnTrace = lender.AchOriginatingDfiId + (9_000_000 + Random.Shared.Next(0, 999_999)).ToString("0000000");
        var now = business.Now;
        var header = new AchFileHeader(lender.AchImmediateDestination!, lender.AchImmediateDestinationName!, lender.AchImmediateOrigin!, lender.AchImmediateOriginName!, now, "A");
        var text = NachaReturnFileSample.Build(header, lender.AchCompanyName!, lender.AchCompanyId!, lender.AchOriginatingDfiId!, business.Today,
            [new AchSampleReturn(traceNumber, returnTrace, code, entry.Amount, routing, account, identification, name, Information: "DEMO RETURN")]);

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{lender.LenderCode}_RETURN_{code}_{now:yyyyMMdd_HHmmss}.ach");
        await File.WriteAllTextAsync(path, text, Encoding.ASCII, ct);
        return path;
    }
}
