using Sls.Domain;

namespace Sls.Application.Servicing;

/// <summary>
/// Plays a loan's payment terms forward to check they pay it off (docs/02-data-model.md, "Payment schedule and
/// payoff check", Q-88). Shared by the Payment Terms page and the loan load.
/// </summary>
internal sealed class TermPlan
{
    public required RepaymentSchedule Schedule { get; init; }
    /// <summary>The loan's next due date once the terms are saved (moved if the schedule no longer has it).</summary>
    public required DateOnly NextDue { get; init; }
    public required List<ScheduledPayment> Remaining { get; init; }
    public required PayoffCalculator.Start Start { get; init; }
    public required decimal Rate { get; init; }
    public required PayoffCalculator.Outcome Outcome { get; init; }
    /// <summary>Periods the loan is deferred (start, end): a gap in the schedule that holds one is allowed (R-80).</summary>
    public IReadOnlyList<(DateOnly Start, DateOnly End)> Deferments { get; set; } = [];

    /// <summary>Entered later = replaces more; a term not saved yet is the newest.</summary>
    public static TermStep Step(PaymentTerm t) =>
        new(t.PaymentTermId == 0 ? long.MaxValue : t.PaymentTermId, t.PaymentTermId, t.ExpectedPaymentAmount, t.NumberOfPayments, t.FirstPaymentDueDate);

    /// <summary>What the borrower owes now, from the day interest hasn't been charged for yet.</summary>
    public static PayoffCalculator.Start StartFor(Loan loan, DateOnly today) =>
        new(loan.LastAccrualDate?.AddDays(1) ?? loan.InterestStartDate, today, loan.PrincipalBalance, loan.InterestAccrued,
            loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived);

    public static TermPlan Build(IEnumerable<PaymentTerm> terms, DateOnly nextDue, PayoffCalculator.Start start, decimal rate) =>
        Build(terms.Select(Step), nextDue, start, rate);

    public static TermPlan Build(IEnumerable<TermStep> steps, DateOnly nextDue, PayoffCalculator.Start start, decimal rate)
    {
        var schedule = RepaymentSchedule.Build(steps);
        // A next due date the new terms took off the schedule moves to the schedule's next date, never earlier.
        if (schedule.Payments.Count > 0 && !schedule.Payments.Any(p => p.DueDate == nextDue)
            && schedule.NextDueAfter(nextDue) is var moved && moved < nextDue.AddMonths(1))
            nextDue = moved;
        var remaining = schedule.From(nextDue);
        return new TermPlan
        {
            Schedule = schedule, NextDue = nextDue, Remaining = remaining, Start = start, Rate = rate,
            Outcome = PayoffCalculator.Run(start, rate, remaining),
        };
    }

    /// <summary>Gaps, too many payments, and terms that don't pay off (with what would).</summary>
    public List<string> Problems(LoanProgram program)
    {
        var problems = Schedule.GapProblems(Deferments);
        // The program's maximum is for the life of the loan (R-97): payments already due count, not only the ones to come.
        if (Schedule.Payments.Count > program.MaximumRepaymentTermMonths)
            problems.Add($"The schedule has {Schedule.Payments.Count} payments in all, {Schedule.Payments.Count - Remaining.Count} of them already due before "
                + $"the next due date ({NextDue:yyyy-MM-dd}), more than the program's maximum of {program.MaximumRepaymentTermMonths} for the life of the loan.");
        if (problems.Count > 0 || Outcome.PaysOff) return problems;

        if (Remaining.Count == 0)
        {
            problems.Add($"No payments are scheduled from the next due date ({NextDue:yyyy-MM-dd}), but {Start.Owed:C} is owed.");
            return problems;
        }
        var last = Remaining[^1];
        var lastStep = Schedule.Steps.Single(s => s.TermId == last.TermId);
        var several = Schedule.Steps.Count(s => Remaining.Any(p => p.TermId == s.TermId)) > 1;
        var text = $"These terms don't pay off the loan: {Outcome.StillOwed:C} would still be owed after the last payment on {last.DueDate:yyyy-MM-dd}.";

        var payment = PayoffCalculator.PaymentNeeded(Start, Rate, Remaining, last.TermId);
        var alreadyDue = Schedule.Payments.Count - Remaining.Count;
        var count = PayoffCalculator.PaymentsNeeded(Start, Rate, Remaining, program.MaximumRepaymentTermMonths - alreadyDue);
        var fixes = new List<string>();
        if (payment is { } p) fixes.Add($"a payment of {p:C}{(several ? " in the last term" : "")}");
        if (count is { } n) fixes.Add($"{lastStep.Count + n - Remaining.Count} payments of {lastStep.Payment:C}{(several ? " in the last term" : "")}");
        text += fixes.Count > 0 ? $" It would pay off with {string.Join(", or ", fixes)}." : "";
        if (count is null)
            text += $" At {lastStep.Payment:C} it won't pay off within the program's maximum of {program.MaximumRepaymentTermMonths} payments for the life of the loan.";
        problems.Add(text);
        return problems;
    }

    /// <summary>A warning when the terms pay the loan off before their last payment.</summary>
    public string? Warning => Outcome.PaysOffEarly && Outcome.Final is { } final
        ? $"These terms pay off the loan early: payment {Outcome.Used} of {Outcome.Scheduled}, {final.Amount:C} on {final.Date:yyyy-MM-dd}."
        : null;

    /// <summary>Records the schedule's disclosure figures on the term and marks its disclosure for the nightly letter run.</summary>
    public void Stamp(PaymentTerm term)
    {
        var financed = Start.Owed;
        term.AmountFinanced = financed;
        term.TotalOfPayments = Outcome.TotalOfPayments;
        term.FinanceCharge = Outcome.TotalOfPayments - financed;
        term.NumberOfPaymentsLeft = Outcome.Used;
        term.FinalPaymentAmount = Outcome.Final?.Amount;
        term.FinalPaymentDueDate = Outcome.Final?.Date;
        term.AnnualPercentageRate = AprCalculator.Calculate(Start.FirstInterestDay, financed, Outcome.Payments);
        term.DisclosureStatus = DisclosureStatuses.Pending;
    }
}
