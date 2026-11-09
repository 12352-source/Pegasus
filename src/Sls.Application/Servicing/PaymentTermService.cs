using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="Replaced">Terms a later term replaced (Q-88): kept for the record, no longer used.</param>
public sealed record LoanTerms(int LoanId, string LoanNumber, int? CurrentPaymentTermId, byte[] LoanRowVersion,
    decimal MinimumPayment, int MaximumTermMonths, DateOnly NextPaymentDueDate, IReadOnlyList<PaymentTerm> Terms, IReadOnlySet<int> Replaced);

/// <summary>What the payoff check found (Q-88). Saving is refused when there are problems.</summary>
public sealed record TermCheck(IReadOnlyList<string> Problems, string? Warning, TermSummary? Summary)
{
    public bool PaysOff => Problems.Count == 0;
}

/// <summary>The schedule from the loan's next due date, as the repayment disclosure would show it.</summary>
public sealed record TermSummary(DateOnly NextDueDate, int Payments, decimal TotalOfPayments, decimal FinanceCharge,
    decimal AnnualPercentageRate, decimal FinalPayment, DateOnly FinalPaymentDate);

public sealed record TermSaved(int PaymentTermId, string? Warning);

/// <summary>
/// The Payment Terms page, also a tab on the Loans page: a loan's terms as one schedule (docs/02-data-model.md,
/// "Payment schedule and payoff check", Q-88). Terms that don't pay the loan off are refused.
/// </summary>
public class PaymentTermService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    /// <summary>What saving terms changes on the loan: its due date can move to the new schedule, and with it the current term.</summary>
    private static readonly FieldKey[] LoanChanges =
    [
        .. new[] { nameof(Loan.NextPaymentDueDate), nameof(Loan.PaymentDueDay), nameof(Loan.CurrentPaymentTermId) }
            .Select(f => new FieldKey(nameof(Loan), f)),
        .. FieldCatalog.PaymentTermDisclosureFields.Select(f => new FieldKey(nameof(PaymentTerm), f)),
    ];

    public async Task<int?> FindLoanIdAsync(string loanNumber, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Loans.Where(l => l.LoanNumber == loanNumber.Trim()).Select(l => (int?)l.LoanId).SingleOrDefaultAsync(ct);
    }

    /// <summary>The loan's terms, newest first.</summary>
    public async Task<LoanTerms?> GetAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId)
            .Select(l => new { l.LoanId, l.LoanNumber, l.CurrentPaymentTermId, l.RowVersion, l.NextPaymentDueDate, l.Program.MinimumPaymentAmount, l.Program.MaximumRepaymentTermMonths })
            .SingleOrDefaultAsync(ct);
        if (loan is null) return null;
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId)
            .OrderByDescending(t => t.FirstPaymentDueDate).ThenByDescending(t => t.PaymentTermId).ToListAsync(ct);
        var replaced = RepaymentSchedule.Build(terms.Select(TermPlan.Step)).Replaced;
        return new LoanTerms(loan.LoanId, loan.LoanNumber, loan.CurrentPaymentTermId, loan.RowVersion,
            loan.MinimumPaymentAmount, loan.MaximumRepaymentTermMonths, loan.NextPaymentDueDate, terms, replaced);
    }

    /// <summary>Runs the payoff check on the term as typed, without saving anything.</summary>
    public async Task<TermCheck> CheckAsync(PaymentTerm edited, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (loan, program, others) = await LoadAsync(db, edited, tracked: false, ct);
        var problems = BasicProblems(edited, program);
        if (problems.Count > 0) return new TermCheck(problems, null, null);
        var plan = Plan(edited, loan, others);
        problems.AddRange(PlanProblems(plan, edited, program));
        problems.AddRange(await GroupProblemsAsync(db, plan, loan, ct));
        return problems.Count > 0 ? new TermCheck(problems, null, null) : new TermCheck(problems, plan.Warning, Summarize(plan));
    }

    /// <summary>Adds the term when its id is 0. Refused unless the loan's schedule, with it, pays the loan off.</summary>
    public async Task<TermSaved> SaveAsync(PaymentTerm edited, byte[]? loanRowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.PaymentTermId == 0;
        var term = isNew ? new PaymentTerm() : await db.PaymentTerms.FindAsync([edited.PaymentTermId], ct)
            ?? throw new ValidationException("This payment term has been deleted.");
        var entry = isNew ? db.PaymentTerms.Add(term) : db.Entry(term);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var (loan, program, others) = await LoadAsync(db, term, tracked: true, ct);
        if (loanRowVersion is not null) db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;
        var problems = BasicProblems(term, program);
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);
        var plan = Plan(term, loan, others);
        EntityEditing.ThrowIfAny([.. PlanProblems(plan, term, program), .. await GroupProblemsAsync(db, plan, loan, ct)]);
        plan.Stamp(term);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        using (allowances.Allow(LoanChanges))
        using (allowances.Allow(BillingGroupService.SoloGroupFields))
        {
            await EntityEditing.SaveAsync(db, ct);
            // Now the new term has its id, point the loan at the term its (possibly moved) due date falls in.
            loan.NextPaymentDueDate = plan.NextDue;
            loan.PaymentDueDay = (byte)plan.NextDue.Day;
            if (plan.Schedule.TermFor(plan.NextDue) is { } termId) loan.CurrentPaymentTermId = termId == 0 ? term.PaymentTermId : termId;
            await BillingGroupService.SyncSoloGroupAsync(db, loan, ct); // a loan alone in its group moves the group's due day with it (Q-106)
            await EntityEditing.SaveAsync(db, ct);
        }
        await tx.CommitAsync(ct);
        return new TermSaved(term.PaymentTermId, plan.Warning);
    }

    private static async Task<(Loan Loan, LoanProgram Program, List<PaymentTerm> Others)> LoadAsync(
        SlsDbContext db, PaymentTerm term, bool tracked, CancellationToken ct)
    {
        var loans = tracked ? db.Loans : db.Loans.AsNoTracking();
        var loan = await loans.SingleOrDefaultAsync(l => l.LoanId == term.LoanId, ct)
            ?? throw new ValidationException("This loan has been deleted.");
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var others = await db.PaymentTerms.AsNoTracking()
            .Where(t => t.LoanId == term.LoanId && t.PaymentTermId != term.PaymentTermId).ToListAsync(ct);
        return (loan, program, others);
    }

    /// <summary>The term on its own: program minimum, a payment count, a due day of 1–28.</summary>
    private static List<string> BasicProblems(PaymentTerm term, LoanProgram program)
    {
        var problems = new List<string>();
        if (term.ExpectedPaymentAmount <= 0) problems.Add("Expected payment must be more than 0.");
        else if (term.ExpectedPaymentAmount < program.MinimumPaymentAmount)
            problems.Add($"Expected payment can't be less than the program's minimum of {program.MinimumPaymentAmount:C}.");
        else if (decimal.Round(term.ExpectedPaymentAmount, 2) != term.ExpectedPaymentAmount) problems.Add("Expected payment can have at most 2 decimal places.");
        if (term.NumberOfPayments < 1) problems.Add("Number of payments must be at least 1.");
        if (term.FirstPaymentDueDate.Day > DueDates.LastDueDay) problems.Add("First payment due date must be on day 1 to 28 of the month.");
        if (term.FirstPaymentDueDate < term.EffectiveDate) problems.Add("First payment due date can't be before the effective date.");
        return problems;
    }

    private TermPlan Plan(PaymentTerm term, Loan loan, List<PaymentTerm> others) =>
        TermPlan.Build([.. others, term], loan.NextPaymentDueDate, TermPlan.StartFor(loan, business.Today), loan.CurrentInterestRate);

    private static List<string> PlanProblems(TermPlan plan, PaymentTerm term, LoanProgram program)
    {
        if (plan.Schedule.Replaced.Contains(term.PaymentTermId) && term.PaymentTermId != 0)
        {
            var newer = plan.Schedule.Steps.Where(s => s.Order > term.PaymentTermId).Min(s => s.FirstDue);
            return [$"A newer term starting {newer:yyyy-MM-dd} replaces this one, so it would never be used. Change the newer term instead."];
        }
        return plan.Problems(program);
    }

    /// <summary>
    /// A loan in a billing group with other loans keeps the group's due day (Q-96): terms that move it are refused until it's moved to a
    /// group of its own. A loan alone in its group can move its own day; the group follows (Q-106).
    /// </summary>
    private static async Task<List<string>> GroupProblemsAsync(SlsDbContext db, TermPlan plan, Loan loan, CancellationToken ct)
    {
        if (loan.BillingGroupId is not { } groupId || !await BillingGroupService.SharesGroupAsync(db, loan, ct)) return [];
        var group = await db.BillingGroups.Where(g => g.BillingGroupId == groupId).Select(g => new { g.PaymentDueDay, g.GroupNumber }).SingleAsync(ct);
        return BillingGroupService.FutureDueDayProblem(plan.Schedule, loan.LoanNumber, plan.NextDue, group.PaymentDueDay) is { } problem
            ? [problem + $" It's in billing group {group.GroupNumber} with other loans; move it to a group of its own first (Billing Groups page)."]
            : [];
    }

    private static TermSummary? Summarize(TermPlan plan)
    {
        if (plan.Outcome.Final is not { } final) return null;
        var term = new PaymentTerm();
        plan.Stamp(term);
        return new TermSummary(plan.NextDue, plan.Outcome.Used, plan.Outcome.TotalOfPayments, term.FinanceCharge!.Value,
            term.AnnualPercentageRate!.Value, final.Amount, final.Date);
    }
}
