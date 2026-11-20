using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Mail;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="Kind">TERMS (pending terms made), REVIEW (terms need staff review), STARTED (repayment started).</param>
public sealed record DefermentAction(string LoanNumber, string Kind, string Detail);

public sealed record DefermentRunSummary(
    DateOnly AsOf, bool DryRun, int DefermentsChecked, IReadOnlyList<DefermentAction> Actions, IReadOnlyList<(string Loan, string Problem)> Failures);

/// <summary>
/// The nightly deferment run (docs/02-data-model.md, "Deferred loans", Q-131). For each open deferment of a deferred loan:
/// the number of days before it ends that its type says (Deferment Type › Pending Terms Days Before), it makes the repayment terms, pending,
/// the way a loan loaded straight into repayment gets them (the program's maximum payments and minimum payment, with the payment search); and
/// marks them for the repayment disclosure. The day after the deferment ends, the loan becomes active with a due date. Terms the search couldn't
/// settle are made without a disclosure and the loan stays deferred until staff review them (Payment Terms page). Safe to rerun.
/// </summary>
public class DefermentRunner(IDbContextFactory<SlsDbContext> dbFactory, BillingGroupAssigner groupAssigner, IEmailSender email)
{
    public const string TermsMade = "TERMS", NeedsReview = "REVIEW", RepaymentStarted = "STARTED";

    public async Task<DefermentRunSummary> RunAsync(DateOnly asOf, bool dryRun, IReadOnlyCollection<string>? onlyLoanNumbers = null, CancellationToken ct = default)
    {
        List<int> ids;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            ids = await db.LoanDeferments.AsNoTracking()
                .Where(d => d.Status == DefermentStatuses.Open && d.Loan.LoanStatus == LoanStatuses.Deferred
                    && (onlyLoanNumbers == null || onlyLoanNumbers.Contains(d.Loan.LoanNumber)))
                .OrderBy(d => d.LoanDefermentId).Select(d => d.LoanDefermentId).ToListAsync(ct);

        var actions = new List<DefermentAction>();
        var failures = new List<(string, string)>();
        foreach (var id in ids)
        {
            try { actions.AddRange(await ProcessAsync(id, asOf, dryRun, ct)); }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException)
            {
                failures.Add((await LoanNumberAsync(id, ct), ex is DbUpdateException ? "changed by someone else during the run; it will be tried again" : ex.Message));
            }
        }
        return new DefermentRunSummary(asOf, dryRun, ids.Count, actions, failures);
    }

    private async Task<string> LoanNumberAsync(int defermentId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanDeferments.AsNoTracking().Where(d => d.LoanDefermentId == defermentId).Select(d => d.Loan.LoanNumber).SingleOrDefaultAsync(ct) ?? "?";
    }

    private async Task<List<DefermentAction>> ProcessAsync(int defermentId, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var deferment = await db.LoanDeferments.Include(d => d.DefermentType).Include(d => d.Loan).ThenInclude(l => l.Program)
            .Include(d => d.Loan).ThenInclude(l => l.PaymentTerms).SingleAsync(d => d.LoanDefermentId == defermentId, ct);
        var loan = deferment.Loan;
        var actions = new List<DefermentAction>();
        var repaymentStart = DefermentRules.RepaymentStarts(deferment.ExpectedEndDate);
        // Pending terms are first due on or after the deferment began; older terms were in force before it and are kept as history.
        var term = loan.PaymentTerms.Where(t => t.FirstPaymentDueDate >= deferment.StartDate).OrderByDescending(t => t.PaymentTermId).FirstOrDefault();

        if (term is null && asOf >= repaymentStart.AddDays(-deferment.DefermentType.PendingTermsDaysBefore))
        {
            term = MakeTerms(loan, deferment.StartDate, repaymentStart, out var found);
            db.PaymentTerms.Add(term);
            LoanTimeline.Add(db, loan, asOf, LoanEventTypes.TermsGenerated, $"Repayment terms generated for when repayment starts {repaymentStart:yyyy-MM-dd}: {LoanTimeline.TermSummary(term)}" + (found ? "" : " (needs staff review; no disclosure)"), LoanTimeline.TermDetails(term), deferment: deferment);
            var emailNote = found ? await EmailAsync(db, loan, term, asOf, dryRun, ct) : "";
            actions.Add(found
                ? new(loan.LoanNumber, TermsMade, $"{term.ExpectedPaymentAmount:C} × {term.NumberOfPayments} from {term.FirstPaymentDueDate:yyyy-MM-dd}; repayment starts {repaymentStart:yyyy-MM-dd}; disclosure queued{emailNote}")
                : new(loan.LoanNumber, NeedsReview, $"The payment search found no exact answer, so the terms are {term.ExpectedPaymentAmount:C} × {term.NumberOfPayments} with no disclosure. "
                    + "Review them on the Payment Terms page (saving them makes the disclosure)."));
            if (!dryRun) await db.SaveChangesAsync(ct);
        }

        if (term is not null && asOf >= repaymentStart)
        {
            if (term.DisclosureStatus is null)
            {
                if (actions.Count == 0)
                    actions.Add(new(loan.LoanNumber, NeedsReview, $"Repayment was due to start {repaymentStart:yyyy-MM-dd} but the pending terms haven't been reviewed. The loan stays deferred until they are."));
            }
            else
            {
                actions.Add(new(loan.LoanNumber, RepaymentStarted, $"Active from {asOf:yyyy-MM-dd}; first payment {term.ExpectedPaymentAmount:C} due {term.FirstPaymentDueDate:yyyy-MM-dd}"));
                if (!dryRun)
                {
                    loan.LoanStatus = LoanStatuses.Active;
                    loan.LoanStatusDate = asOf;
                    loan.CurrentPaymentTermId = term.PaymentTermId;
                    loan.NextPaymentDueDate = term.FirstPaymentDueDate;
                    loan.PaymentDueDay = (byte)term.FirstPaymentDueDate.Day;
                    loan.PartialPaymentAmount = 0m; // repayment starts clean (Q-135 c)
                    deferment.Status = DefermentStatuses.Ended;
                    deferment.EndDate = deferment.ExpectedEndDate;
                    LoanTimeline.Add(db, loan, asOf, LoanEventTypes.DefermentEnded, $"Deferment ended; repayment started: first payment {LoanTimeline.Money(term.ExpectedPaymentAmount)} due {term.FirstPaymentDueDate:yyyy-MM-dd}", deferment: deferment);
                    await db.SaveChangesAsync(ct);
                    // Every active loan joins its borrower's billing group (Q-106); if that fails the billing job tries again.
                    try { await groupAssigner.AssignAsync(loan.LoanId, ct); }
                    catch (Exception ex) when (ex is ValidationException or DbUpdateException) { }
                }
            }
        }
        return actions;
    }

    /// <summary>
    /// Emails the borrower the program's repayment notice (Q-131, 2026-11-18) when the pending terms are made; the disclosure itself comes from the letter run.
    /// Returns a note for the report. A missing template, address or a failed send never stops the terms being made.
    /// </summary>
    private async Task<string> EmailAsync(SlsDbContext db, Loan loan, PaymentTerm term, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        if (loan.Program.RepaymentNoticeEmailTemplateCode is not { } code) return "; no repayment notice email is set on the program";
        var template = await db.CorrespondenceTemplates.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TemplateCode == code && t.Channel == CorrespondenceChannels.Email && t.IsActive, ct);
        if (template is null || string.IsNullOrWhiteSpace(template.Body)) return $"; email template {code} is missing, inactive or empty, so no email was sent";
        var borrower = await db.People.AsNoTracking().Include(p => p.Addresses)
            .Where(p => db.LoanParties.Any(lp => lp.LoanId == loan.LoanId && lp.Role == PartyRoles.Borrower && lp.PersonId == p.PersonId)).FirstOrDefaultAsync(ct);
        if (borrower is null || string.IsNullOrWhiteSpace(borrower.Email)) return "; no email address on file, so no email was sent";
        if (dryRun) return "; email would be sent";

        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == loan.LenderId, ct);
        var address = borrower.Addresses.FirstOrDefault(a => a.IsPrimary) ?? borrower.Addresses.FirstOrDefault();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AccountNumber"] = borrower.AccountNumber, ["LoanNumber"] = loan.LoanNumber, ["RoleCode"] = PartyRoles.Borrower, ["SourceAccountNumber"] = loan.SourceAccountNumber,
            ["FirstName"] = borrower.FirstName, ["MiddleInitial"] = borrower.MiddleInitial, ["LastName"] = borrower.LastName,
            ["AddressLine1"] = address?.AddressLine1, ["AddressLine2"] = address?.AddressLine2, ["AddressLine3"] = address?.AddressLine3,
            ["City"] = address?.City, ["StateProvince"] = address?.StateProvince, ["PostalCode"] = address?.PostalCode, ["Country"] = address?.CountryCode,
            ["LenderName"] = lender.LenderName, ["BorrowerCallCenterPhone"] = lender.BorrowerCallCenterPhone,
            ["NextPaymentDueDate"] = BillRules.Date(term.FirstPaymentDueDate), ["ScheduledPayment"] = BillRules.Money(term.ExpectedPaymentAmount),
            ["AmountPastDue"] = BillRules.Money(0m), ["DaysPastDue"] = "0", ["LateFeeAmount"] = BillRules.Money(0m), ["OtherFeesAmount"] = BillRules.Money(0m),
            ["PrincipalBalance"] = BillRules.Money(loan.PrincipalBalance), ["InterestAccrued"] = BillRules.Money(InterestMath.ToCents(loan.InterestAccrued)),
            ["TodayDate"] = BillRules.Date(asOf),
        };
        var result = await email.SendAsync(new EmailMessage(borrower.Email.Trim(), LateNoticeRules.Render(template.Subject ?? "", values), LateNoticeRules.Render(template.Body, values)), ct);
        return result.Sent ? "; email sent" : $"; the email couldn't be sent ({result.Problem})";
    }

    /// <summary>The terms a loan gets when repayment starts: the program's maximum payments and minimum payment (Q-88), found by the search (Q-131).</summary>
    private static PaymentTerm MakeTerms(Loan loan, DateOnly defermentStart, DateOnly repaymentStart, out bool found)
    {
        var program = loan.Program;
        var rate = loan.CurrentInterestRate;
        var start = TermPlan.StartFor(loan, repaymentStart);
        var firstDue = DueDates.FirstDueDate(repaymentStart, program.DaysToFirstPayment);
        // The program's maximum is for the life of the loan (Q-147): payments scheduled before the deferment began are taken off it.
        var counted = RepaymentSchedule.Build(loan.PaymentTerms.Where(t => t.FirstPaymentDueDate < defermentStart).Select(TermPlan.Step)).Payments.Count;
        var result = RepaymentTermSearch.Find(start, rate, firstDue, program.MaximumRepaymentTermMonths - counted, program.MinimumPaymentAmount);
        var term = new PaymentTerm
        {
            LoanId = loan.LoanId, ExpectedPaymentAmount = result.Payment, NumberOfPayments = result.Count,
            EffectiveDate = repaymentStart, FirstPaymentDueDate = firstDue,
        };
        var plan = TermPlan.Build([term], firstDue, start, rate);
        found = result.Found && plan.Outcome.PaysOff;
        if (found) plan.Stamp(term); // marks the disclosure Pending, so the letter run makes it
        return term;
    }
}
