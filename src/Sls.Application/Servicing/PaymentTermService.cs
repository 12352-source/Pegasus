using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="Replaced">Terms a later term replaced (Q-88): kept for the record, no longer used.</param>
public sealed record LoanTerms(int LoanId, string LoanNumber, int? CurrentPaymentTermId, byte[] LoanRowVersion,
    decimal MinimumPayment, int MaximumTermMonths, DateOnly? NextPaymentDueDate, IReadOnlyList<PaymentTerm> Terms, IReadOnlySet<int> Replaced,
    string LoanStatus = LoanStatuses.Active, DateOnly? RepaymentStarts = null, DateOnly? PendingDue = null);

/// <summary>What the payoff check found (Q-88). Saving is refused when there are problems.</summary>
public sealed record TermCheck(IReadOnlyList<string> Problems, string? Warning, TermSummary? Summary)
{
    public bool PaysOff => Problems.Count == 0;
}

/// <summary>The schedule from the loan's next due date, as the repayment disclosure would show it.</summary>
public sealed record TermSummary(DateOnly NextDueDate, int Payments, decimal TotalOfPayments, decimal FinanceCharge,
    decimal AnnualPercentageRate, decimal FinalPayment, DateOnly FinalPaymentDate);

public sealed record TermSaved(int PaymentTermId, string? Warning);

/// <summary>One step of a reduced-payment plan, as staff type it (R-97).</summary>
public sealed record PlanStep(decimal Payment, int Count, DateOnly FirstDue);

/// <summary>The final term Pegasus works out after a plan's steps: the rest of the payments (R-97).</summary>
public sealed record PlanRest(decimal Payment, int Count, DateOnly FirstDue, DateOnly LastDue);

/// <summary>What a reduced-payment plan would do, without saving it.</summary>
public sealed record PlanCheck(IReadOnlyList<string> Problems, string? Warning, TermSummary? Summary, PlanRest? Rest)
{
    public bool PaysOff => Problems.Count == 0;
}

public sealed record PlanSaved(IReadOnlyList<int> PaymentTermIds, string? Warning);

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
            .Select(l => new { l.LoanId, l.LoanNumber, l.CurrentPaymentTermId, l.RowVersion, l.NextPaymentDueDate, l.LoanStatus, l.RepaymentTriggerDate, l.InterestStartDate, l.Program.MinimumPaymentAmount, l.Program.MaximumRepaymentTermMonths })
            .SingleOrDefaultAsync(ct);
        if (loan is null) return null;
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId)
            .OrderByDescending(t => t.FirstPaymentDueDate).ThenByDescending(t => t.PaymentTermId).ToListAsync(ct);
        var replaced = RepaymentSchedule.Build(terms.Select(TermPlan.Step)).Replaced;
        // A deferred loan's pending terms are those first due on or after its deferment began (older terms were in force before it).
        var from = await db.LoanDeferments.AsNoTracking().Where(d => d.LoanId == loanId && d.Status == DefermentStatuses.Open).Select(d => (DateOnly?)d.StartDate).MaxAsync(ct) ?? loan.InterestStartDate;
        var pendingDue = loan.NextPaymentDueDate is null ? terms.Where(t => t.FirstPaymentDueDate >= from).Select(t => (DateOnly?)t.FirstPaymentDueDate).Min() : null;
        return new LoanTerms(loan.LoanId, loan.LoanNumber, loan.CurrentPaymentTermId, loan.RowVersion,
            loan.MinimumPaymentAmount, loan.MaximumRepaymentTermMonths, loan.NextPaymentDueDate, terms, replaced, loan.LoanStatus, loan.RepaymentTriggerDate, pendingDue);
    }

    /// <summary>Runs the payoff check on the term as typed, without saving anything.</summary>
    public async Task<TermCheck> CheckAsync(PaymentTerm edited, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (loan, program, others) = await LoadAsync(db, edited, tracked: false, ct);
        var problems = BasicProblems(edited, program, await permissions.GetForCurrentUserAsync(ct));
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
        var problems = BasicProblems(term, program, set);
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
            LoanTimeline.RecordTerm(db, loan, term, business.Today, first: isNew && others.Count == 0, edited: !isNew); // Timeline (Q-136), saved with the loan's second save
            // Now the new term has its id, point the loan at the term its (possibly moved) due date falls in.
            if (loan.NextPaymentDueDate is null) // a deferred loan only gets its pending term
            {
                await EntityEditing.SaveAsync(db, ct);
                await tx.CommitAsync(ct);
                return new TermSaved(term.PaymentTermId, plan.Warning);
            }
            loan.NextPaymentDueDate = plan.NextDue;
            loan.PaymentDueDay = (byte)plan.NextDue.Day;
            if (plan.Schedule.TermFor(plan.NextDue) is { } termId) loan.CurrentPaymentTermId = termId == 0 ? term.PaymentTermId : termId;
            await BillingGroupService.SyncSoloGroupAsync(db, loan, ct); // a loan alone in its group moves the group's due day with it (Q-106)
            await EntityEditing.SaveAsync(db, ct);
        }
        await tx.CommitAsync(ct);
        return new TermSaved(term.PaymentTermId, plan.Warning);
    }

    /// <summary>A reduced step may be under the program's minimum payment only for staff granted Payment Term › Is Reduced Payment (R-97, Q-147).</summary>
    private static DateOnly DueOrThrow(DateOnly? due) => due ?? throw new ValidationException("A reduced-payment plan can't be made while a loan is deferred. Add or change its pending term instead.");

    private static bool CanGoBelowMinimum(PermissionSet set) => set.CanUpdate(nameof(PaymentTerm), nameof(PaymentTerm.IsReducedPayment));

    /// <summary>Runs a reduced-payment plan (R-97) without saving anything: the steps as typed plus the rest Pegasus works out.</summary>
    public async Task<PlanCheck> CheckPlanAsync(int loanId, IReadOnlyList<PlanStep> steps, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (loan, program, others) = await LoadAsync(db, new PaymentTerm { LoanId = loanId }, tracked: false, ct);
        var (built, problems) = BuildPlan(loan, program, others, steps, set);
        if (built is null) return new PlanCheck(problems, null, null, null);
        problems.AddRange(built.Plan.Problems(program));
        if (problems.Count == 0) problems.AddRange(await GroupProblemsAsync(db, built.Plan, loan, ct));
        return problems.Count > 0
            ? new PlanCheck(problems, null, null, built.Rest)
            : new PlanCheck(problems, built.Plan.Warning, Summarize(built.Plan), built.Rest);
    }

    /// <summary>
    /// Adds every step of the plan, and the rest, as terms in one transaction (R-97). Refused unless the whole schedule
    /// pays the loan off, like any saved term. One repayment disclosure goes out for the loan.
    /// </summary>
    public async Task<PlanSaved> SavePlanAsync(int loanId, IReadOnlyList<PlanStep> steps, byte[]? loanRowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (loan, program, others) = await LoadAsync(db, new PaymentTerm { LoanId = loanId }, tracked: true, ct);
        if (loanRowVersion is not null) db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;
        var (built, problems) = BuildPlan(loan, program, others, steps, set);
        EntityEditing.ThrowIfAny(problems);
        problems.AddRange(built!.Plan.Problems(program));
        if (problems.Count == 0) problems.AddRange(await GroupProblemsAsync(db, built.Plan, loan, ct));
        EntityEditing.ThrowIfAny(problems);

        var saved = new Dictionary<int, PaymentTerm>(); // the plan's temporary term ids → the rows being added
        foreach (var (fakeId, edited) in built.Terms)
        {
            var term = new PaymentTerm();
            EntityEditing.CopyEdits(db.PaymentTerms.Add(term), edited, set, isNew: true);
            built.Plan.Stamp(term);
            saved[fakeId] = term;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        using (allowances.Allow(LoanChanges))
        using (allowances.Allow(BillingGroupService.SoloGroupFields))
        {
            await EntityEditing.SaveAsync(db, ct);
            var firstStep = others.Count == 0; // Timeline (Q-136), saved with the loan's second save
            foreach (var newTerm in saved.Values.OrderBy(t => t.PaymentTermId)) { LoanTimeline.RecordTerm(db, loan, newTerm, business.Today, first: firstStep); firstStep = false; }
            loan.NextPaymentDueDate = built.Plan.NextDue;
            loan.PaymentDueDay = (byte)built.Plan.NextDue.Day;
            if (built.Plan.Schedule.TermFor(built.Plan.NextDue) is { } termId)
                loan.CurrentPaymentTermId = saved.TryGetValue(termId, out var added) ? added.PaymentTermId : termId;
            await BillingGroupService.SyncSoloGroupAsync(db, loan, ct);
            await EntityEditing.SaveAsync(db, ct);
        }
        await tx.CommitAsync(ct);
        return new PlanSaved([.. saved.Values.Select(t => t.PaymentTermId)], built.Plan.Warning);
    }

    private sealed record BuiltPlan(List<(int FakeId, PaymentTerm Term)> Terms, TermPlan Plan, PlanRest? Rest);

    /// <summary>
    /// The plan's steps as terms (R-97), then the rest: the program's maximum minus every payment already counted, at the
    /// lowest level payment that pays the loan off (the minimum, with fewer payments, if that's lower). No rest if the steps
    /// pay the loan off, or the maximum is used up.
    /// </summary>
    private (BuiltPlan? Built, List<string> Problems) BuildPlan(
        Loan loan, LoanProgram program, List<PaymentTerm> others, IReadOnlyList<PlanStep> steps, PermissionSet set)
    {
        var problems = new List<string>();
        if (steps.Count == 0) problems.Add("Add at least one reduced-payment step.");
        var today = business.Today;
        // Every step pays at least one month's interest on the principal today, so the balance never grows (Q-147).
        var floor = Math.Ceiling(loan.PrincipalBalance * loan.CurrentInterestRate / 100m / 12m * 100m) / 100m;
        var terms = new List<(int FakeId, PaymentTerm Term)>();
        for (var i = 0; i < steps.Count; i++)
        {
            var (s, label) = (steps[i], $"Step {i + 1}: ");
            if (s.Payment <= 0) problems.Add(label + "the payment must be more than 0.");
            else if (decimal.Round(s.Payment, 2) != s.Payment) problems.Add(label + "the payment can have at most 2 decimal places.");
            else if (s.Payment < floor)
                problems.Add(label + $"the payment must be at least one month of interest, {floor:C} ({loan.PrincipalBalance:C} at {loan.CurrentInterestRate}% a year).");
            else if (s.Payment < program.MinimumPaymentAmount && !CanGoBelowMinimum(set))
                problems.Add(label + $"the payment is under the program's minimum of {program.MinimumPaymentAmount:C}. Only staff granted Payment Term › Is Reduced Payment can go below it.");
            if (s.Count < 1) problems.Add(label + "the number of payments must be at least 1.");
            if (s.FirstDue.Day > DueDates.LastDueDay) problems.Add(label + "the first payment due date must be on day 1 to 28 of the month.");
            if (i > 0 && (s.FirstDue.Year, s.FirstDue.Month).CompareTo((steps[i - 1].FirstDue.Year, steps[i - 1].FirstDue.Month)) <= 0)
                problems.Add(label + "steps must be in date order, each starting in a later month than the one before.");
            terms.Add((-(i + 1), new PaymentTerm
            {
                LoanId = loan.LoanId, ExpectedPaymentAmount = s.Payment, NumberOfPayments = s.Count, FirstPaymentDueDate = s.FirstDue,
                EffectiveDate = s.FirstDue < today ? s.FirstDue : today, IsReducedPayment = true,
            }));
        }
        if (problems.Count > 0) return (null, problems);

        var start = TermPlan.StartFor(loan, today);
        // A step the plan adds is newer than anything on the loan, and later steps are newer than earlier ones.
        IEnumerable<TermStep> All(IEnumerable<(int FakeId, PaymentTerm Term)> added) => others.Select(TermPlan.Step)
            .Concat(added.Select(a => new TermStep(long.MaxValue - 1000 - a.FakeId, a.FakeId, a.Term.ExpectedPaymentAmount, a.Term.NumberOfPayments, a.Term.FirstPaymentDueDate)));
        TermPlan Play(IEnumerable<(int FakeId, PaymentTerm Term)> added) => TermPlan.Build(All(added), DueOrThrow(loan.NextPaymentDueDate), start, loan.CurrentInterestRate);

        var plan = Play(terms);
        PlanRest? rest = null;
        var last = terms[^1].Term;
        var restFirst = last.FirstPaymentDueDate.AddMonths(last.NumberOfPayments);
        var restCount = program.MaximumRepaymentTermMonths - plan.Schedule.Payments.Count;
        if (!plan.Outcome.PaysOff && restCount >= 1)
        {
            var restId = -(steps.Count + 1);
            var restTerm = new PaymentTerm
            {
                LoanId = loan.LoanId, ExpectedPaymentAmount = program.MinimumPaymentAmount, NumberOfPayments = restCount,
                FirstPaymentDueDate = restFirst, EffectiveDate = today,
            };
            terms.Add((restId, restTerm));
            plan = Play(terms);
            if (PayoffCalculator.PaymentNeeded(start, loan.CurrentInterestRate, plan.Remaining, restId) is { } needed)
            {
                restTerm.ExpectedPaymentAmount = Math.Max(needed, program.MinimumPaymentAmount);
                plan = Play(terms);
                if (restTerm.ExpectedPaymentAmount > needed) // the minimum pays off sooner: only as many payments as it takes
                {
                    restTerm.NumberOfPayments = Math.Max(1, plan.Outcome.Used - plan.Remaining.Count(p => p.TermId != restId));
                    plan = Play(terms);
                }
            }
            var lastDue = plan.Remaining.Where(p => p.TermId == restId).Select(p => (DateOnly?)p.DueDate).LastOrDefault() ?? restFirst;
            rest = new PlanRest(restTerm.ExpectedPaymentAmount, restTerm.NumberOfPayments, restFirst, lastDue);
        }
        return (new BuiltPlan(terms, plan, rest), problems);
    }

    private static async Task<(Loan Loan, LoanProgram Program, List<PaymentTerm> Others)> LoadAsync(
        SlsDbContext db, PaymentTerm term, bool tracked, CancellationToken ct)
    {
        var loans = tracked ? db.Loans : db.Loans.AsNoTracking();
        var loan = await loans.Include(l => l.Deferments).SingleOrDefaultAsync(l => l.LoanId == term.LoanId, ct)
            ?? throw new ValidationException("This loan has been deleted.");
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var others = await db.PaymentTerms.AsNoTracking()
            .Where(t => t.LoanId == term.LoanId && t.PaymentTermId != term.PaymentTermId).ToListAsync(ct);
        return (loan, program, others);
    }

    /// <summary>The term on its own: program minimum, a payment count, a due day of 1–28.</summary>
    private static List<string> BasicProblems(PaymentTerm term, LoanProgram program, PermissionSet set)
    {
        var problems = new List<string>();
        if (term.ExpectedPaymentAmount <= 0) problems.Add("Expected payment must be more than 0.");
        else if (term.ExpectedPaymentAmount < program.MinimumPaymentAmount && !(term.IsReducedPayment && CanGoBelowMinimum(set))) // only a reduced step, for staff granted it (R-97)
            problems.Add($"Expected payment can't be less than the program's minimum of {program.MinimumPaymentAmount:C}.");
        else if (decimal.Round(term.ExpectedPaymentAmount, 2) != term.ExpectedPaymentAmount) problems.Add("Expected payment can have at most 2 decimal places.");
        if (term.NumberOfPayments < 1) problems.Add("Number of payments must be at least 1.");
        if (term.FirstPaymentDueDate.Day > DueDates.LastDueDay) problems.Add("First payment due date must be on day 1 to 28 of the month.");
        if (term.FirstPaymentDueDate < term.EffectiveDate) problems.Add("First payment due date can't be before the effective date.");
        return problems;
    }

    /// <summary>
    /// The loan's schedule with this term. A deferred loan's terms are pending (R-77): they are checked as they will be when repayment starts,
    /// from the first of their due dates, with what is owed projected to the day repayment starts.
    /// </summary>
    private TermPlan Plan(PaymentTerm term, Loan loan, List<PaymentTerm> others)
    {
        var terms = new List<PaymentTerm>([.. others, term]);
        var deferred = loan.NextPaymentDueDate is null;
        var nextDue = loan.NextPaymentDueDate ?? PendingTerms.FirstDue(loan, terms) ?? terms.Min(t => t.FirstPaymentDueDate);
        var start = TermPlan.StartFor(loan, deferred ? loan.RepaymentTriggerDate ?? business.Today : business.Today);
        var plan = TermPlan.Build(terms, nextDue, start, loan.CurrentInterestRate);
        plan.Deferments = [.. loan.Deferments.Where(d => d.Status != DefermentStatuses.Cancelled).Select(d => (d.StartDate, d.ExpectedEndDate))];
        return plan;
    }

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
