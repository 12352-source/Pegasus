using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record BillingGroupSummary(int BillingGroupId, string BorrowerAccountNumber, string BorrowerName, string LenderName,
    byte PaymentDueDay, string PaymentMethod, int ActiveLoans, string? Description);

/// <param name="Share">This loan's part of the group's total scheduled payment, 0–1. 0 for a loan that's no longer active.</param>
public sealed record GroupLoanView(int LoanId, string LoanNumber, string LoanTypeCode, string LoanStatus, DateOnly NextPaymentDueDate,
    decimal ScheduledPayment, decimal Share);

/// <param name="Problems">Why the loan can't join; empty if it can.</param>
public sealed record GroupCandidate(int LoanId, string LoanNumber, string LoanTypeCode, IReadOnlyList<string> Problems);

public sealed record BillingGroupDetail(BillingGroup Group, string BorrowerAccountNumber, string BorrowerName, string LenderCode, string LenderName,
    decimal LenderAchDiscount, IReadOnlyList<GroupLoanView> Loans, IReadOnlyList<GroupCandidate> Candidates);

/// <summary>One loan's piece of a group payment as it would be (or was) applied.</summary>
public sealed record GroupPieceView(int LoanId, string LoanNumber, decimal ScheduledPayment, decimal Amount, decimal Interest, decimal LateFee,
    decimal Principal, DateOnly DueDateBefore, DateOnly DueDateAfter, bool PaysOff);

public sealed record GroupPaymentView(GroupPayment Payment, IReadOnlyList<GroupPieceView> Pieces);

/// <summary>
/// The Billing Groups page and group payments (Q-96, docs/02-data-model.md "BillingGroup"): loans billed together, one
/// payment split across them by their scheduled payments, reversed as a whole.
/// </summary>
public class BillingGroupService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    SaveAllowances allowances, BusinessClock business)
{
    public const int MaxResults = 200;

    private static readonly string[] AchFields = [nameof(BillingGroup.PaymentMethod), nameof(BillingGroup.AchRoutingNumber), nameof(BillingGroup.AchAccountNumber)];

    // ---- Finding and viewing ----------------------------------------------------------------------------------

    public async Task<List<BillingGroupSummary>> SearchAsync(int? groupNumber, string? borrowerAccountNumber, string? borrowerName, CancellationToken ct = default)
    {
        var account = Trim(borrowerAccountNumber);
        var name = Trim(borrowerName);
        if (groupNumber is null && account is null && name is null) throw new ValidationException("Enter at least one thing to search by.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.BillingGroups.AsNoTracking();
        if (groupNumber is { } id) query = query.Where(g => g.BillingGroupId == id);
        if (account is not null) query = query.Where(g => g.Person.AccountNumber == account);
        if (name is not null) query = query.Where(g => g.Person.LastName.StartsWith(name) || g.Person.FirstName.StartsWith(name));
        return await query.OrderBy(g => g.BillingGroupId).Take(MaxResults)
            .Select(g => new BillingGroupSummary(g.BillingGroupId, g.Person.AccountNumber, g.Person.FirstName + " " + g.Person.LastName, g.Lender.LenderName,
                g.PaymentDueDay, g.PaymentMethod, g.Loans.Count(l => l.LoanStatus == LoanStatuses.Active), g.Description))
            .ToListAsync(ct);
    }

    public async Task<BillingGroupDetail?> GetAsync(int groupId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var group = await db.BillingGroups.AsNoTracking().SingleOrDefaultAsync(g => g.BillingGroupId == groupId, ct);
        if (group is null) return null;
        var person = await db.People.AsNoTracking().Where(p => p.PersonId == group.PersonId)
            .Select(p => new { p.AccountNumber, Name = p.FirstName + " " + p.LastName }).SingleAsync(ct);
        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == group.LenderId, ct);

        var members = await db.Loans.AsNoTracking().Where(l => l.BillingGroupId == groupId).OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToListAsync(ct);
        var schedules = await SchedulesAsync(db, members.Select(l => l.LoanId), ct);
        var scheduled = members.ToDictionary(l => l.LoanId, l => l.LoanStatus == LoanStatuses.Active ? schedules[l.LoanId].AmountDue(l.NextPaymentDueDate) : 0m);
        var total = scheduled.Values.Sum();
        var loans = members.Select(l => new GroupLoanView(l.LoanId, l.LoanNumber, l.LoanTypeCode, l.LoanStatus, l.NextPaymentDueDate,
            scheduled[l.LoanId], total > 0 ? scheduled[l.LoanId] / total : 0m)).ToList();

        // The borrower's other loans with this lender, with why each can't join (if it can't).
        var others = await db.Loans.AsNoTracking()
            .Where(l => l.LenderId == group.LenderId && l.BillingGroupId != groupId && l.LoanStatus == LoanStatuses.Active
                && l.Parties.Any(p => p.Role == PartyRoles.Borrower && p.PersonId == group.PersonId))
            .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToListAsync(ct);
        var candidates = new List<GroupCandidate>();
        foreach (var loan in others)
            candidates.Add(new GroupCandidate(loan.LoanId, loan.LoanNumber, loan.LoanTypeCode, await JoinProblemsAsync(db, group, loan, ct)));

        return new BillingGroupDetail(group, person.AccountNumber, person.Name, lender.LenderCode, lender.LenderName, lender.AchRateDiscount, loans, candidates);
    }

    public string? MaskedAchAccountNumber(BillingGroup group) =>
        group.AchAccountNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null;

    // ---- Creating, describing, joining and leaving -------------------------------------------------------------

    /// <summary>
    /// Starts a group from one of the borrower's loans: the group takes the loan's borrower, lender, due day,
    /// payment method and bank details, so nothing about that loan changes.
    /// </summary>
    public async Task<int> CreateAsync(int firstLoanId, string? description, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        RequireJoin(set);
        if (!set.CanCreate(nameof(BillingGroup))) throw new FieldPermissionException(["add Billing Group records"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == firstLoanId, ct) ?? throw new ValidationException("This loan isn't on file.");
        if (loan.BillingGroupId is { } existing) throw new ValidationException($"Loan {loan.LoanNumber} is already in billing group {existing}.");
        if (loan.LoanStatus != LoanStatuses.Active) throw new ValidationException($"Loan {loan.LoanNumber} is {loan.LoanStatus}. Only active loans can be grouped.");
        var borrowerId = await db.LoanParties.Where(p => p.LoanId == loan.LoanId && p.Role == PartyRoles.Borrower).Select(p => p.PersonId).SingleAsync(ct);

        var group = new BillingGroup
        {
            PersonId = borrowerId, LenderId = loan.LenderId, PaymentDueDay = loan.PaymentDueDay, PaymentMethod = loan.PaymentMethod,
            AchRoutingNumber = loan.AchRoutingNumber, AchAccountNumber = loan.AchAccountNumber, Description = Trim(description),
        };
        var problems = new List<string>();
        if (group.Description?.Length > 100) problems.Add("Description can be at most 100 characters.");
        if (FutureDueDayProblem(await ScheduleAsync(db, loan.LoanId, ct), loan.LoanNumber, loan.NextPaymentDueDate, loan.PaymentDueDay) is { } dayProblem) problems.Add(dayProblem);
        EntityEditing.ThrowIfAny(problems);

        db.BillingGroups.Add(group);
        loan.BillingGroup = group;
        await EntityEditing.SaveAsync(db, ct);
        return group.BillingGroupId;
    }

    public async Task SaveDescriptionAsync(int groupId, byte[] rowVersion, string? description, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var group = await FindTrackedAsync(db, groupId, rowVersion, ct);
        group.Description = Trim(description);
        if (group.Description?.Length > 100) throw new ValidationException("Description can be at most 100 characters.");
        await EntityEditing.SaveAsync(db, ct); // the guard checks Update on the description
    }

    /// <summary>Adds an active loan of the group's borrower and lender, on the group's due day. It takes the group's payment method and bank details.</summary>
    public async Task AddLoanAsync(int groupId, int loanId, CancellationToken ct = default)
    {
        RequireJoin(await permissions.GetForCurrentUserAsync(ct));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var group = await db.BillingGroups.AsNoTracking().SingleOrDefaultAsync(g => g.BillingGroupId == groupId, ct)
            ?? throw new ValidationException("This billing group isn't on file.");
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("This loan isn't on file.");
        EntityEditing.ThrowIfAny(await JoinProblemsAsync(db, group, loan, ct));

        loan.BillingGroupId = groupId;
        if (group.PaymentMethod == PaymentMethods.Ach)
        {
            var discount = await db.Lenders.Where(l => l.LenderId == loan.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            LoanAch.SignUp(loan, discount, group.AchRoutingNumber!, group.AchAccountNumber!);
        }
        else LoanAch.Leave(loan);
        using (allowances.Allow(LoanAch.GroupCopiedFields))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Takes a loan out. It keeps the payment method and bank details it had, and can then be changed on its own.</summary>
    public async Task RemoveLoanAsync(int groupId, int loanId, CancellationToken ct = default)
    {
        RequireJoin(await permissions.GetForCurrentUserAsync(ct));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId && l.BillingGroupId == groupId, ct)
            ?? throw new ValidationException("That loan isn't in this billing group.");
        loan.BillingGroupId = null;
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Puts the group, and with it every loan in it, on ACH with these bank details (Q-13 discount on each loan).</summary>
    public async Task SignUpAchAsync(int groupId, byte[] rowVersion, string routingNumber, string accountNumber, CancellationToken ct = default)
    {
        routingNumber = routingNumber.Trim();
        accountNumber = accountNumber.Trim();
        var problems = new List<string>();
        if (!BankNumbers.IsValidRoutingNumber(routingNumber)) problems.Add("Routing number isn't a valid 9-digit ABA routing number.");
        if (!BankNumbers.IsValidAccountNumber(accountNumber)) problems.Add("Account number must be 4 to 17 digits.");
        EntityEditing.ThrowIfAny(problems);

        await ChangeAchAsync(groupId, rowVersion, async (db, group, loans) =>
        {
            group.PaymentMethod = PaymentMethods.Ach;
            group.AchRoutingNumber = routingNumber;
            group.AchAccountNumber = protector.Protect(accountNumber);
            var discount = await db.Lenders.Where(l => l.LenderId == group.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            foreach (var loan in loans) LoanAch.SignUp(loan, discount, group.AchRoutingNumber, group.AchAccountNumber);
        }, ct);
    }

    /// <summary>Takes the group and its loans off ACH: paper billing, the discount put back on each loan.</summary>
    public Task LeaveAchAsync(int groupId, byte[] rowVersion, CancellationToken ct = default) =>
        ChangeAchAsync(groupId, rowVersion, (_, group, loans) =>
        {
            if (group.PaymentMethod != PaymentMethods.Ach) throw new ValidationException("This billing group isn't on ACH.");
            group.PaymentMethod = PaymentMethods.PaperBill;
            group.AchRoutingNumber = null;
            group.AchAccountNumber = null;
            loans.ForEach(LoanAch.Leave);
            return Task.CompletedTask;
        }, ct);

    private async Task ChangeAchAsync(int groupId, byte[] rowVersion, Func<SlsDbContext, BillingGroup, List<Loan>, Task> change, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (AchFields.FirstOrDefault(f => !set.CanUpdate(nameof(BillingGroup), f)) is { } missing)
            throw new FieldPermissionException([$"update Billing Group › {FieldCatalog.Humanize(missing)}"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var group = await FindTrackedAsync(db, groupId, rowVersion, ct);
        var loans = await db.Loans.Where(l => l.BillingGroupId == groupId).ToListAsync(ct);
        await change(db, group, loans);
        using (allowances.Allow(LoanAch.GroupCopiedFields))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// Why <paramref name="loan"/> can't join <paramref name="group"/> (docs/02-data-model.md, "Joining and leaving a group"):
    /// active, not in another group, the group's borrower, lender and due day (now and in its future terms), the same ACH pull
    /// day as the group's other loans, and room for it.
    /// </summary>
    private static async Task<List<string>> JoinProblemsAsync(SlsDbContext db, BillingGroup group, Loan loan, CancellationToken ct)
    {
        var problems = new List<string>();
        if (loan.BillingGroupId == group.BillingGroupId) return [$"Loan {loan.LoanNumber} is already in this group."];
        if (loan.BillingGroupId is { } other) problems.Add($"It's in billing group {other}. Take it out of that group first.");
        if (loan.LoanStatus != LoanStatuses.Active) problems.Add($"It's {loan.LoanStatus}. Only active loans can be grouped.");
        if (loan.LenderId != group.LenderId) problems.Add("It belongs to a different lender. Each lender has its own ACH file, so a group has one lender.");
        var isBorrower = await db.LoanParties.AnyAsync(p => p.LoanId == loan.LoanId && p.Role == PartyRoles.Borrower && p.PersonId == group.PersonId, ct);
        if (!isBorrower) problems.Add("The group's borrower isn't this loan's borrower.");
        if (loan.PaymentDueDay != group.PaymentDueDay)
            problems.Add($"It's due on day {loan.PaymentDueDay}; the group's loans are due on day {group.PaymentDueDay}. Change its payment terms first.");
        else if (FutureDueDayProblem(await ScheduleAsync(db, loan.LoanId, ct), loan.LoanNumber, loan.NextPaymentDueDate, group.PaymentDueDay) is { } dayProblem) problems.Add(dayProblem);

        var members = await db.Loans.AsNoTracking().Where(l => l.BillingGroupId == group.BillingGroupId && l.LoanStatus == LoanStatuses.Active)
            .Select(l => new { l.LoanNumber, l.Program.AchDebitDaysBeforeDue, l.Program.BillDaysBeforeDue }).ToListAsync(ct);
        if (members.Count >= BillingGroup.MaxLoans) problems.Add($"The group already has {BillingGroup.MaxLoans} active loans, the most a bill has room for.");
        var days = await db.LoanPrograms.Where(p => p.LoanTypeCode == loan.LoanTypeCode).Select(p => new { p.AchDebitDaysBeforeDue, p.BillDaysBeforeDue }).SingleAsync(ct);
        if (members.FirstOrDefault(m => m.AchDebitDaysBeforeDue != days.AchDebitDaysBeforeDue) is { } differs)
            problems.Add($"Its program debits ACH {days.AchDebitDaysBeforeDue} day(s) before the due date, but loan {differs.LoanNumber}'s debits {differs.AchDebitDaysBeforeDue}. A group is debited on one date.");
        if (members.FirstOrDefault(m => m.BillDaysBeforeDue != days.BillDaysBeforeDue) is { } billDiffers)
            problems.Add($"Its program bills {days.BillDaysBeforeDue} days before the due date, but loan {billDiffers.LoanNumber}'s bills {billDiffers.BillDaysBeforeDue}. A group gets one bill.");
        return problems;
    }

    /// <summary>A loan's terms that move its due day later on would take it off the group's day (Q-96).</summary>
    internal static string? FutureDueDayProblem(RepaymentSchedule schedule, string loanNumber, DateOnly from, byte dueDay) =>
        schedule.From(from).FirstOrDefault(p => p.DueDate.Day != dueDay) is { DueDate: var moved } && moved != default
            ? $"Loan {loanNumber}'s payment terms move its due date to day {moved.Day} from {moved:yyyy-MM-dd}, off the group's day {dueDay}."
            : null;

    private static void RequireJoin(PermissionSet set)
    {
        if (!set.CanUpdate(nameof(Loan), nameof(Loan.BillingGroupId))) throw new FieldPermissionException(["update Loan › Billing Group Id"]);
    }

    private static async Task<BillingGroup> FindTrackedAsync(SlsDbContext db, int groupId, byte[] rowVersion, CancellationToken ct)
    {
        var group = await db.BillingGroups.SingleOrDefaultAsync(g => g.BillingGroupId == groupId, ct) ?? throw new ValidationException("This billing group isn't on file.");
        db.Entry(group).Property(g => g.RowVersion).OriginalValue = rowVersion;
        return group;
    }

    private static async Task<RepaymentSchedule> ScheduleAsync(SlsDbContext db, int loanId, CancellationToken ct) =>
        (await SchedulesAsync(db, [loanId], ct))[loanId];

    private static async Task<Dictionary<int, RepaymentSchedule>> SchedulesAsync(SlsDbContext db, IEnumerable<int> loanIds, CancellationToken ct)
    {
        var ids = loanIds.ToList();
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => ids.Contains(t.LoanId)).ToListAsync(ct);
        return ids.ToDictionary(id => id, id => RepaymentSchedule.Build(terms.Where(t => t.LoanId == id).Select(TermPlan.Step)));
    }

    // ---- Group payments ----------------------------------------------------------------------------------------

    /// <summary>How a payment would be split and applied, without saving anything (shown before posting).</summary>
    public async Task<List<GroupPieceView>> PreviewPaymentAsync(int groupId, decimal amount, DateOnly effectiveDate, string? applicationCode, CancellationToken ct = default)
    {
        var (pieces, code) = await PlanAsync(groupId, amount, effectiveDate, applicationCode, ct);
        var views = new List<GroupPieceView>();
        foreach (var piece in pieces)
        {
            if (piece.Amount == 0)
            {
                views.Add(new(piece.LoanId, piece.LoanNumber, piece.Scheduled, 0m, 0m, 0m, 0m, piece.NextDue, piece.NextDue, false));
                continue;
            }
            await using var scratch = await dbFactory.CreateDbContextAsync(ct); // never saved
            var ledger = (await LoanLedger.LoadAsync(scratch, piece.LoanId, effectiveDate, ct))!;
            var payment = NewPiece(piece.LoanId, effectiveDate, PaymentSources.Check, code, group: null);
            Apply(ledger, payment, piece.Amount);
            views.Add(new(piece.LoanId, piece.LoanNumber, piece.Scheduled, piece.Amount, payment.InterestAmount, payment.LateFeeAmount, payment.PrincipalAmount,
                payment.DueDateBefore, payment.DueDateAfter, ledger.Loan.LoanStatus == LoanStatuses.PaidOff));
        }
        return views;
    }

    /// <summary>Posts one payment to the group: each loan's piece is posted as an ordinary payment, all saved together.</summary>
    public async Task<int> PostPaymentAsync(int groupId, decimal amount, DateOnly effectiveDate, string source, string? applicationCode, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(GroupPayment))) throw new FieldPermissionException(["add Group Payment records"]);
        if (!set.CanCreate(nameof(Payment))) throw new FieldPermissionException(["add Payment records"]);
        if (!PaymentSources.All.Contains(source)) throw new ValidationException("Choose where the payment came from.");

        var (pieces, code) = await PlanAsync(groupId, amount, effectiveDate, applicationCode, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var groupPayment = new GroupPayment
        {
            BillingGroupId = groupId, TotalAmount = amount, EffectiveDate = effectiveDate, ProcessedDate = business.Today, PaymentSource = source,
            ApplicationCode = code?.ApplicationCode,
        };
        db.GroupPayments.Add(groupPayment);
        foreach (var piece in pieces.Where(p => p.Amount > 0))
        {
            var ledger = (await LoanLedger.LoadAsync(db, piece.LoanId, effectiveDate, ct))!;
            Apply(ledger, NewPiece(piece.LoanId, effectiveDate, source, code, groupPayment), piece.Amount);
            ledger.WriteJournal(accrualRunId: null);
        }
        using (allowances.Allow(LoanLedger.ChangedFields))
            await EntityEditing.SaveAsync(db, ct);
        return groupPayment.GroupPaymentId;
    }

    /// <summary>Reverses a group payment: every loan's piece, saved together. An ACH return does the same.</summary>
    public async Task ReversePaymentAsync(int groupPaymentId, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(GroupPayment), nameof(GroupPayment.IsReversed))) throw new FieldPermissionException(["update Group Payment › Is Reversed"]);
        if (!set.CanUpdate(nameof(Payment), nameof(Payment.IsReversed))) throw new FieldPermissionException(["update Payment › Is Reversed"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var groupPayment = await db.GroupPayments.SingleOrDefaultAsync(g => g.GroupPaymentId == groupPaymentId, ct)
            ?? throw new ValidationException("This group payment isn't on file.");
        if (groupPayment.IsReversed) throw new ValidationException("This group payment has already been reversed.");
        db.Entry(groupPayment).Property(g => g.RowVersion).OriginalValue = rowVersion;

        var pieces = await db.Payments.AsNoTracking().Where(p => p.GroupPaymentId == groupPaymentId && !p.IsReversed)
            .Select(p => new { p.PaymentId, p.LoanId, p.EffectiveDate }).ToListAsync(ct);
        foreach (var piece in pieces)
        {
            var ledger = (await LoanLedger.LoadAsync(db, piece.LoanId, piece.EffectiveDate, ct))!;
            var payment = await db.Payments.SingleAsync(p => p.PaymentId == piece.PaymentId, ct); // the row the ledger loaded
            ledger.Recalculate(piece.EffectiveDate, add: null, reverse: payment, business.Today);
            ledger.WriteJournal(accrualRunId: null);
        }
        groupPayment.IsReversed = true;
        using (allowances.Allow(LoanLedger.ChangedFields))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>The group's payments, newest first, each with its pieces.</summary>
    public async Task<List<GroupPaymentView>> ListPaymentsAsync(int groupId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var payments = await db.GroupPayments.AsNoTracking().Where(g => g.BillingGroupId == groupId)
            .OrderByDescending(g => g.EffectiveDate).ThenByDescending(g => g.GroupPaymentId).Take(100).ToListAsync(ct);
        var ids = payments.Select(p => p.GroupPaymentId).ToList();
        var pieces = await db.Payments.AsNoTracking().Where(p => p.GroupPaymentId != null && ids.Contains(p.GroupPaymentId.Value))
            .Select(p => new { p.GroupPaymentId, p.LoanId, p.Loan.LoanNumber, p.InterestAmount, p.LateFeeAmount, p.PrincipalAmount, p.DueDateBefore, p.DueDateAfter })
            .ToListAsync(ct);
        return payments.Select(g => new GroupPaymentView(g, pieces.Where(p => p.GroupPaymentId == g.GroupPaymentId).OrderBy(p => p.LoanNumber)
            .Select(p => new GroupPieceView(p.LoanId, p.LoanNumber, 0m, p.InterestAmount + p.LateFeeAmount + p.PrincipalAmount, p.InterestAmount,
                p.LateFeeAmount, p.PrincipalAmount, p.DueDateBefore, p.DueDateAfter, false)).ToList())).ToList();
    }

    private sealed record PlannedPiece(int LoanId, string LoanNumber, decimal Scheduled, DateOnly NextDue, decimal Amount);

    /// <summary>The split (docs/02-data-model.md, "How a group payment is split"), checked against each loan's limit on the effective date.</summary>
    private async Task<(List<PlannedPiece> Pieces, PaymentApplicationCode? Code)> PlanAsync(
        int groupId, decimal amount, DateOnly effectiveDate, string? applicationCode, CancellationToken ct)
    {
        var problems = new List<string>();
        if (amount <= 0) problems.Add("Enter the payment amount.");
        else if (decimal.Round(amount, 2) != amount) problems.Add("The amount can have at most 2 decimal places.");
        if (effectiveDate > business.Today) problems.Add("The effective date can't be in the future.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.BillingGroups.AnyAsync(g => g.BillingGroupId == groupId, ct)) throw new ValidationException("This billing group isn't on file.");
        PaymentApplicationCode? code = null;
        if (!string.IsNullOrWhiteSpace(applicationCode))
            code = await db.PaymentApplicationCodes.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationCode == applicationCode.Trim() && c.IsActive, ct)
                ?? throw new ValidationException("Choose an active payment code.");

        var loans = await db.Loans.AsNoTracking().Where(l => l.BillingGroupId == groupId && l.LoanStatus == LoanStatuses.Active)
            .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).Select(l => new { l.LoanId, l.LoanNumber, l.LoanOpenDate, l.NextPaymentDueDate }).ToListAsync(ct);
        if (loans.Count == 0) throw new ValidationException("This billing group has no active loans to pay.");
        if (loans.FirstOrDefault(l => effectiveDate < l.LoanOpenDate) is { } early)
            throw new ValidationException($"The effective date can't be before loan {early.LoanNumber} opened on {early.LoanOpenDate:yyyy-MM-dd}.");

        var shares = new List<GroupSplit.Share>();
        var scheduled = new Dictionary<int, decimal>();
        for (var i = 0; i < loans.Count; i++)
        {
            await using var scratch = await dbFactory.CreateDbContextAsync(ct); // LimitOn changes the loan; never saved
            var ledger = (await LoanLedger.LoadAsync(scratch, loans[i].LoanId, effectiveDate, ct))!;
            scheduled[loans[i].LoanId] = ledger.ScheduledPayment; // before LimitOn rewinds the due date
            shares.Add(new GroupSplit.Share(loans[i].LoanId, scheduled[loans[i].LoanId],
                ledger.LimitOn(effectiveDate, code?.ApplicationMethod ?? ApplicationMethods.Standard), i));
        }

        IReadOnlyList<(int LoanId, decimal Amount)> split;
        try { split = GroupSplit.Split(amount, shares); }
        catch (ArgumentException ex)
        {
            throw new ValidationException(code is null || code.ApplicationMethod == ApplicationMethods.Standard
                ? ex.Message + " Payments can't be more than the payoff (Q-63)."
                : ex.Message + $" Payment code {code.ApplicationCode} puts it all on {ApplicationMethods.Describe(code.ApplicationMethod).ToLowerInvariant()}, so it can't be more than that (Q-91).");
        }
        return (split.Select((s, i) => new PlannedPiece(s.LoanId, loans[i].LoanNumber, scheduled[s.LoanId], loans[i].NextPaymentDueDate, s.Amount)).ToList(), code);
    }

    private Payment NewPiece(int loanId, DateOnly effectiveDate, string source, PaymentApplicationCode? code, GroupPayment? group)
    {
        var payment = new Payment { LoanId = loanId, EffectiveDate = effectiveDate, ProcessedDate = business.Today, PaymentSource = source, GroupPayment = group };
        if (code is not null) (payment.ApplicationCode, payment.ApplicationMethod, payment.AdvancesDueDate) = (code.ApplicationCode, code.ApplicationMethod, code.AdvancesDueDate);
        return payment;
    }

    private void Apply(LoanLedger ledger, Payment payment, decimal amount)
    {
        try { ledger.Recalculate(payment.EffectiveDate, (payment, amount), reverse: null, business.Today); }
        catch (PaymentTooLargeException ex) { throw new ValidationException($"Loan {ledger.Loan.LoanNumber}: {ex.Message}"); }
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
