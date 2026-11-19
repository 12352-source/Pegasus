using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>Writes the milestone events of a loan's Timeline (docs/02-data-model.md, "LoanEvent", R-83 – R-85, Q-136).</summary>
public static class LoanTimeline
{
    public const int MaxSummaryLength = 200, MaxDetailsLength = 2000;

    /// <summary>
    /// Adds an event to <paramref name="db"/> without saving, so it is written in the same save (the same transaction) as the thing it records.
    /// The event never holds an SSN, driver license or bank account number: callers pass only plain facts about the loan.
    /// </summary>
    public static LoanEvent Add(SlsDbContext db, Loan loan, DateOnly date, string type, string summary, string? details = null, int? termId = null, LoanDeferment? deferment = null)
    {
        var e = new LoanEvent
        {
            EventDate = date, EventType = type, Summary = Clip(summary, MaxSummaryLength)!, Details = Clip(details, MaxDetailsLength),
            PaymentTermId = termId is > 0 ? termId : null,
        };
        if (loan.LoanId == 0) e.Loan = loan; else e.LoanId = loan.LoanId;
        if (deferment is not null) { if (deferment.LoanDefermentId == 0) e.LoanDeferment = deferment; else e.LoanDefermentId = deferment.LoanDefermentId; }
        db.LoanEvents.Add(e);
        return e;
    }

    /// <summary>Same, for code that has only the loan's id.</summary>
    public static LoanEvent Add(SlsDbContext db, int loanId, DateOnly date, string type, string summary, string? details = null, int? termId = null, int? defermentId = null)
    {
        var e = new LoanEvent
        {
            LoanId = loanId, EventDate = date, EventType = type, Summary = Clip(summary, MaxSummaryLength)!, Details = Clip(details, MaxDetailsLength),
            PaymentTermId = termId is > 0 ? termId : null, LoanDefermentId = defermentId is > 0 ? defermentId : null,
        };
        db.LoanEvents.Add(e);
        return e;
    }

    private static string? Clip(string? text, int max) => text is null ? null : text.Length <= max ? text : text[..(max - 1)] + "…";

    public static string Money(decimal amount) => amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));
    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>One line: "10 payments of $100.00 from 2026-11-01".</summary>
    public static string TermSummary(PaymentTerm t) =>
        $"{t.NumberOfPayments} payment{(t.NumberOfPayments == 1 ? "" : "s")} of {Money(t.ExpectedPaymentAmount)} from {Day(t.FirstPaymentDueDate)}";

    /// <summary>The terms, shown: the figures the repayment disclosure prints, as far as they are known on the term (R-84).</summary>
    public static string TermDetails(PaymentTerm t)
    {
        var last = t.FinalPaymentDueDate ?? t.FirstPaymentDueDate.AddMonths(Math.Max(0, t.NumberOfPayments - 1));
        var lines = new List<string>
        {
            $"Payment: {Money(t.ExpectedPaymentAmount)}",
            $"Number of payments: {t.NumberOfPayments}",
            $"First payment due: {Day(t.FirstPaymentDueDate)}",
            $"Last payment due: {Day(last)}",
        };
        if (t.FinalPaymentAmount is { } final && t.FinalPaymentDueDate is { } finalDue) lines.Add($"Final payment: {Money(final)} on {Day(finalDue)}");
        if (t.AnnualPercentageRate is { } apr) lines.Add($"APR: {apr.ToString("0.000###", CultureInfo.InvariantCulture)}%");
        if (t.AmountFinanced is { } financed) lines.Add($"Amount financed: {Money(financed)}");
        if (t.FinanceCharge is { } charge) lines.Add($"Finance charge: {Money(charge)}");
        if (t.TotalOfPayments is { } total) lines.Add($"Total of payments: {Money(total)}");
        return string.Join("\n", lines);
    }

    /// <summary>Records a term that was just added or edited, now that its id is known.</summary>
    public static void RecordTerm(SlsDbContext db, Loan loan, PaymentTerm term, DateOnly date, bool first, bool edited = false) =>
        Add(db, loan, date, first ? LoanEventTypes.TermsGenerated : LoanEventTypes.TermsChanged,
            (edited ? "Terms edited: " : first ? "Repayment terms generated: " : "Terms changed: ") + TermSummary(term), TermDetails(term), term.PaymentTermId);

    /// <summary>A deferment starts (granted, or a loan that loads deferred).</summary>
    public static void RecordDefermentBegan(SlsDbContext db, Loan loan, LoanDeferment d, DateOnly date) =>
        Add(db, loan, date, LoanEventTypes.DefermentBegan,
            $"Deferment began ({d.DefermentTypeCode}): {Day(d.StartDate)} to {Day(d.ExpectedEndDate)}; repayment starts {Day(DefermentRules.RepaymentStarts(d.ExpectedEndDate))}",
            $"Type: {d.DefermentTypeCode}\nFirst day: {Day(d.StartDate)}\nLast day: {Day(d.ExpectedEndDate)}\nRepayment starts: {Day(DefermentRules.RepaymentStarts(d.ExpectedEndDate))}"
            + (string.IsNullOrWhiteSpace(d.Note) ? "" : $"\nNote: {d.Note}"), deferment: d);
}
