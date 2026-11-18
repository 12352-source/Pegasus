using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <param name="State">What the deferment is waiting for; see <see cref="DeferredLoansReportService"/>.</param>
public sealed record DeferredLoanRow(
    int LoanId, string LoanNumber, string? BorrowerName, string? BorrowerAccountNumber, string LoanTypeCode, string DefermentTypeCode,
    DateOnly StartDate, DateOnly RepaymentStarts, decimal PrincipalBalance, decimal InterestOwed, string State, bool NeedsAttention, int? DaysOverdue);

/// <summary>
/// The Deferred Loans report (docs/02-data-model.md, "Deferred loans", Q-131): every loan in an open deferment, with what it is waiting for:
/// no terms yet; pending terms with their disclosure queued or sent; terms needing review (the payment search found no exact answer, so there is
/// no disclosure, and repayment can't start until staff review them on the Payment Terms page); or overdue (repayment was due to start).
/// </summary>
public class DeferredLoansReportService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, BusinessClock business)
{
    public const string WaitingForTerms = "Waiting: terms not made yet", DisclosureQueued = "Pending terms, disclosure queued",
        DisclosureSent = "Pending terms, disclosure sent", NeedsReview = "Terms need review";

    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanView(nameof(LoanDeferment), nameof(LoanDeferment.ExpectedEndDate));

    public async Task<List<DeferredLoanRow>> GetAsync(CancellationToken ct = default)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the deferred loans report"]);
        var today = business.Today;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.LoanDeferments.AsNoTracking()
            .Where(d => d.Status == DefermentStatuses.Open && d.Loan.LoanStatus == LoanStatuses.Deferred)
            .Select(d => new
            {
                d.LoanId, d.Loan.LoanNumber, d.Loan.LoanTypeCode, d.DefermentTypeCode, d.StartDate, d.ExpectedEndDate, d.Loan.PrincipalBalance, d.Loan.InterestAccrued,
                Borrower = d.Loan.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => new { p.Person.FirstName, p.Person.LastName, p.Person.AccountNumber }).FirstOrDefault(),
                TermCount = d.Loan.PaymentTerms.Count(t => t.FirstPaymentDueDate >= d.StartDate), // older terms were in force before the deferment
                Latest = d.Loan.PaymentTerms.Where(t => t.FirstPaymentDueDate >= d.StartDate).OrderByDescending(t => t.PaymentTermId).Select(t => t.DisclosureStatus).FirstOrDefault(), // the newest term is the one that counts
            }).ToListAsync(ct);

        return rows.Select(d =>
        {
            var start = DefermentRules.RepaymentStarts(d.ExpectedEndDate);
            var state = d.TermCount == 0 ? WaitingForTerms
                : d.Latest is null ? NeedsReview
                : d.Latest == DisclosureStatuses.Pending ? DisclosureQueued : DisclosureSent;
            var overdue = today >= start ? today.DayNumber - start.DayNumber : (int?)null;
            return new DeferredLoanRow(d.LoanId, d.LoanNumber, d.Borrower is null ? null : $"{d.Borrower.FirstName} {d.Borrower.LastName}", d.Borrower?.AccountNumber,
                d.LoanTypeCode, d.DefermentTypeCode, d.StartDate, start, d.PrincipalBalance, Math.Max(0m, InterestMath.ToCents(d.InterestAccrued)), state,
                state == NeedsReview || overdue is not null, overdue);
        })
        .OrderByDescending(r => r.NeedsAttention).ThenBy(r => r.RepaymentStarts).ThenBy(r => r.LoanNumber).ToList();
    }
}
