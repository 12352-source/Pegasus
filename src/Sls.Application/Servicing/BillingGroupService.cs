using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record BillingGroupSummary(int BillingGroupId, byte GroupNumber, string BorrowerAccountNumber, string BorrowerName, string LenderName,
    byte PaymentDueDay, string PaymentMethod, int ActiveLoans, string? Description);

/// <param name="Weight">What a payment would be split by today: the loan's line on the group's latest bill, or its scheduled payment (Q-106).</param>
/// <param name="FromBill">Weight is from a bill (otherwise the scheduled payment).</param>
/// <param name="Share">This loan's part of the group's total weight, 0–1. 0 for a loan that's no longer active.</param>
public sealed record GroupLoanView(int LoanId, string LoanNumber, string LoanTypeCode, string LoanStatus, DateOnly? NextPaymentDueDate,
    decimal ScheduledPayment, decimal Weight, bool FromBill, decimal Share);

/// <param name="Problems">Why the loan can't join; empty if it can.</param>
/// <param name="InGroupNumber">The group it is in now, if it would be moved from another one.</param>
public sealed record GroupCandidate(int LoanId, string LoanNumber, string LoanTypeCode, byte? InGroupNumber, IReadOnlyList<string> Problems);

public sealed record BillingGroupDetail(BillingGroup Group, string BorrowerAccountNumber, string BorrowerName, string LenderCode, string LenderName,
    decimal LenderAchDiscount, IReadOnlyList<GroupLoanView> Loans, IReadOnlyList<GroupCandidate> Candidates);

/// <summary>One loan's piece of a group payment as it would be (or was) applied.</summary>
public sealed record GroupPieceView(int LoanId, string LoanNumber, decimal Weight, decimal Amount, decimal Interest, decimal LateFee,
    decimal Principal, DateOnly? DueDateBefore, DateOnly? DueDateAfter, bool PaysOff);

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

    /// <param name="groupNumber">The borrower's group number (50-74). On its own it finds every borrower's group with that number, so give the account too.</param>
    public async Task<List<BillingGroupSummary>> SearchAsync(int? groupNumber, string? borrowerAccountNumber, string? borrowerName, CancellationToken ct = default)
    {
        var account = Trim(borrowerAccountNumber);
        var name = Trim(borrowerName);
        if (groupNumber is null && account is null && name is null) throw new ValidationException("Enter at least one thing to search by.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.BillingGroups.AsNoTracking();
        if (groupNumber is { } number) query = query.Where(g => g.GroupNumber == number);
        if (account is not null) query = query.Where(g => g.Person.AccountNumber == account);
        if (name is not null) query = query.Where(g => g.Person.LastName.StartsWith(name) || g.Person.FirstName.StartsWith(name));
        return await query.OrderBy(g => g.Person.AccountNumber).ThenBy(g => g.GroupNumber).Take(MaxResults)
            .Select(g => new BillingGroupSummary(g.BillingGroupId, g.GroupNumber, g.Person.AccountNumber, g.Person.FirstName + " " + g.Person.LastName, g.Lender.LenderName,
                g.Loans.Where(l => l.LoanStatus == LoanStatuses.Active).Select(l => (byte?)l.PaymentDueDay).FirstOrDefault() ?? g.PaymentDueDay,
                g.PaymentMethod, g.Loans.Count(l => l.LoanStatus == LoanStatuses.Active), g.Description))
            .ToListAsync(ct);
    }

    /// <summary>The group a borrower's account number and a group number name (as printed on the bill's return stub), or nothing.</summary>
    public async Task<int?> FindGroupIdAsync(string? borrowerAccountNumber, int groupNumber, CancellationToken ct = default)
    {
        var account = Trim(borrowerAccountNumber) ?? throw new ValidationException("Enter the borrower's account number.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BillingGroups.AsNoTracking().Where(g => g.Person.AccountNumber == account && g.GroupNumber == groupNumber)
            .Select(g => (int?)g.BillingGroupId).SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// How the group's payments are split as of a day (Q-106): each loan's line on the group's latest bill made on or before then,
    /// else its scheduled payment (see <see cref="GroupSplit.Weights"/>).
    /// </summary>
    private static async Task<Dictionary<int, (decimal Weight, bool FromBill)>> WeightsAsync(
        SlsDbContext db, int groupId, IReadOnlyDictionary<int, decimal> scheduled, DateOnly day, CancellationToken ct)
    {
        var billed = await db.BillingStatements.AsNoTracking()
            .Where(b => b.BillingGroupId == groupId && b.BilledDate <= day && b.PrintStatus != BillPrintStatuses.Replaced && b.PrintStatus != BillPrintStatuses.Cancelled)
            .OrderByDescending(b => b.BilledDate).ThenByDescending(b => b.BillingStatementId)
            .Select(b => b.Loans.Select(l => new { l.LoanId, l.TotalDue }).ToList()).FirstOrDefaultAsync(ct);
        return GroupSplit.Weights(scheduled.Keys, (billed ?? []).ToDictionary(l => l.LoanId, l => l.TotalDue), scheduled);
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
        if (members.FirstOrDefault(l => l.LoanStatus == LoanStatuses.Active) is { } liveLoan) group.PaymentDueDay = liveLoan.PaymentDueDay.Value; // the loans' day now (Q-106); not saved
        var schedules = await SchedulesAsync(db, members.Select(l => l.LoanId), ct);
        var scheduled = members.ToDictionary(l => l.LoanId, l => l.LoanStatus == LoanStatuses.Active ? schedules[l.LoanId].AmountDue(l.NextPaymentDueDate.Value) : 0m);
        var weights = await WeightsAsync(db, groupId, members.Where(l => l.LoanStatus == LoanStatuses.Active).ToDictionary(l => l.LoanId, l => scheduled[l.LoanId]), business.Today, ct);
        var total = weights.Values.Sum(w => w.Weight);
        var loans = members.Select(l =>
        {
            var (weight, fromBill) = weights.GetValueOrDefault(l.LoanId);
            return new GroupLoanView(l.LoanId, l.LoanNumber, l.LoanTypeCode, l.LoanStatus, l.NextPaymentDueDate,
                scheduled[l.LoanId], weight, fromBill, total > 0 ? weight / total : 0m);
        }).ToList();

        // The borrower's other loans with this lender (in this group they're not shown; in another group they'd move here), with why each can't join.
        var others = await db.Loans.AsNoTracking()
            .Where(l => l.LenderId == group.LenderId && l.BillingGroupId != groupId && l.LoanStatus == LoanStatuses.Active
                && l.Parties.Any(p => p.Role == PartyRoles.Borrower && p.PersonId == group.PersonId))
            .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).ToListAsync(ct);
        var candidates = new List<GroupCandidate>();
        var otherGroups = await db.BillingGroups.AsNoTracking().Where(g => g.PersonId == group.PersonId).ToDictionaryAsync(g => g.BillingGroupId, g => g.GroupNumber, ct);
        foreach (var loan in others)
            candidates.Add(new GroupCandidate(loan.LoanId, loan.LoanNumber, loan.LoanTypeCode, loan.BillingGroupId is { } og ? otherGroups.GetValueOrDefault(og) : null,
                await JoinProblemsAsync(db, group, loan, ct)));

        return new BillingGroupDetail(group, person.AccountNumber, person.Name, lender.LenderCode, lender.LenderName, lender.AchRateDiscount, loans, candidates);
    }

    public string? MaskedAchAccountNumber(BillingGroup group) =>
        group.AchAccountNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null;

    // ---- Creating, describing, joining and leaving -------------------------------------------------------------

    /// <summary>
    /// Moves one of the borrower's loans to a new group of its own (Q-106): the group takes the loan's borrower, lender, due day,
    /// payment method and bank details, so nothing about that loan changes, and the next free number (51, 52…). Refused for a loan
    /// that's already alone in its group.
    /// </summary>
    public async Task<int> CreateAsync(int firstLoanId, string? description, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        RequireJoin(set);
        if (!set.CanCreate(nameof(BillingGroup))) throw new FieldPermissionException(["add Billing Group records"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == firstLoanId, ct) ?? throw new ValidationException("This loan isn't on file.");
        if (loan.LoanStatus != LoanStatuses.Active) throw new ValidationException($"Loan {loan.LoanNumber} is {loan.LoanStatus}. Only active loans can be grouped.");
        if (loan.BillingGroupId is { } current && !await SharesGroupAsync(db, loan, ct))
            throw new ValidationException($"Loan {loan.LoanNumber} is already alone in billing group {await db.BillingGroups.Where(g => g.BillingGroupId == current).Select(g => g.GroupNumber).SingleAsync(ct)}.");
        var borrowerId = await db.LoanParties.Where(p => p.LoanId == loan.LoanId && p.Role == PartyRoles.Borrower).Select(p => p.PersonId).SingleAsync(ct);

        var number = BillingGroupAssigner.NextFreeNumber(await db.BillingGroups.Where(g => g.PersonId == borrowerId).Select(g => g.GroupNumber).ToListAsync(ct))
            ?? throw BillingGroupAssigner.NoNumberLeft();
        var group = BillingGroupAssigner.NewGroupFor(loan, borrowerId, number, Trim(description));
        var problems = new List<string>();
        if (group.Description?.Length > 100) problems.Add("Description can be at most 100 characters.");
        if (FutureDueDayProblem(await ScheduleAsync(db, loan.LoanId, ct), loan.LoanNumber, loan.NextPaymentDueDate.Value, loan.PaymentDueDay.Value) is { } dayProblem) problems.Add(dayProblem);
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

    /// <summary>
    /// Adds an active loan of the group's borrower and lender, on the group's due day. It takes the group's payment method and bank
    /// details. A loan in another group of the borrower is moved here (Q-106); a group left with no loans and no history is removed.
    /// </summary>
    public async Task AddLoanAsync(int groupId, int loanId, CancellationToken ct = default)
    {
        RequireJoin(await permissions.GetForCurrentUserAsync(ct));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var group = await db.BillingGroups.AsNoTracking().SingleOrDefaultAsync(g => g.BillingGroupId == groupId, ct)
            ?? throw new ValidationException("This billing group isn't on file.");
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("This loan isn't on file.");
        EntityEditing.ThrowIfAny(await JoinProblemsAsync(db, group, loan, ct));
        await AlignDueDayAsync(db, groupId, loan.PaymentDueDay.Value, ct);

        var oldGroupId = loan.BillingGroupId;
        loan.BillingGroupId = groupId;
        if (group.PaymentMethod == PaymentMethods.Ach)
        {
            var discount = await db.Lenders.Where(l => l.LenderId == loan.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            LoanAch.SignUp(db, business.Today, loan, discount, group.AchRoutingNumber!, group.AchAccountNumber!, group.AchAccountType);
        }
        else LoanAch.Leave(db, business.Today, loan);
        var removed = oldGroupId is { } old && old != groupId && await RemoveIfUnusedAsync(db, old, loan.LoanId, ct);
        FieldKey[] allowed = [.. LoanAch.GroupCopiedFields, .. SoloGroupFields, .. (removed ? [new FieldKey(nameof(BillingGroup), FieldCatalog.DeleteField)] : Array.Empty<FieldKey>())];
        using (allowances.Allow(allowed))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Removes a group that has no loans left and nothing on file pointing at it (bills, payments, disclosures), so its number can be used again.</summary>
    private static async Task<bool> RemoveIfUnusedAsync(SlsDbContext db, int groupId, int movingLoanId, CancellationToken ct)
    {
        if (await db.Loans.AnyAsync(l => l.BillingGroupId == groupId && l.LoanId != movingLoanId, ct)
            || await db.BillingStatements.AnyAsync(b => b.BillingGroupId == groupId, ct)
            || await db.GroupPayments.AnyAsync(p => p.BillingGroupId == groupId, ct)
            || await db.RepaymentDisclosures.AnyAsync(d => d.BillingGroupId == groupId, ct)) return false;
        db.BillingGroups.Remove(await db.BillingGroups.SingleAsync(g => g.BillingGroupId == groupId, ct));
        return true;
    }

    /// <summary>Brings the group's stored due day up to its loans' day now, when a loan joins (see <see cref="JoinProblemsAsync"/>). Allow <see cref="SoloGroupFields"/> for the save.</summary>
    internal static async Task AlignDueDayAsync(SlsDbContext db, int groupId, byte day, CancellationToken ct)
    {
        var group = await db.BillingGroups.SingleAsync(g => g.BillingGroupId == groupId, ct);
        if (group.PaymentDueDay != day) group.PaymentDueDay = day;
    }

    /// <summary>The loan has other active loans in its group, so it pays the group's way (its due day, payment method and bank details are the group's).</summary>
    internal static async Task<bool> SharesGroupAsync(SlsDbContext db, Loan loan, CancellationToken ct) =>
        loan.BillingGroupId is { } groupId
        && await db.Loans.AnyAsync(l => l.BillingGroupId == groupId && l.LoanId != loan.LoanId && l.LoanStatus == LoanStatuses.Active, ct);

    /// <summary>What a loan alone in its group changes on the group when its own due day, payment method or bank details change (Q-106).</summary>
    internal static readonly FieldKey[] SoloGroupFields =
    [
        new(nameof(BillingGroup), nameof(BillingGroup.PaymentDueDay)), new(nameof(BillingGroup), nameof(BillingGroup.PaymentMethod)),
        new(nameof(BillingGroup), nameof(BillingGroup.AchRoutingNumber)), new(nameof(BillingGroup), nameof(BillingGroup.AchAccountNumber)),
        new(nameof(BillingGroup), nameof(BillingGroup.AchAccountType)), new(nameof(BillingGroup), nameof(BillingGroup.AchPrenoteDate)), // new details are tested again
    ];

    /// <summary>
    /// A loan alone in its group keeps the group in step with itself (Q-106): the group's due day, payment method and bank details become
    /// the loan's. Call before saving, and allow <see cref="SoloGroupFields"/> for that save. Does nothing if the group has other loans.
    /// </summary>
    internal static async Task SyncSoloGroupAsync(SlsDbContext db, Loan loan, CancellationToken ct)
    {
        if (loan.BillingGroupId is not { } groupId || await SharesGroupAsync(db, loan, ct)) return;
        var group = await db.BillingGroups.SingleAsync(g => g.BillingGroupId == groupId, ct);
        group.PaymentDueDay = loan.PaymentDueDay.Value;
        // Different bank details (or a different method) are a different account: the prenote test starts over.
        if (group.PaymentMethod != loan.PaymentMethod || group.AchRoutingNumber != loan.AchRoutingNumber || group.AchAccountType != loan.AchAccountType
            || !(group.AchAccountNumber ?? []).AsSpan().SequenceEqual(loan.AchAccountNumber ?? []))
            group.AchPrenoteDate = null;
        group.PaymentMethod = loan.PaymentMethod;
        group.AchRoutingNumber = loan.AchRoutingNumber;
        group.AchAccountNumber = loan.AchAccountNumber;
        group.AchAccountType = loan.AchAccountType;
    }

    /// <summary>Moves a loan out of the group to a new group of its own (Q-106). It keeps the payment method and bank details it had. Returns the new group's id.</summary>
    public async Task<int> RemoveLoanAsync(int groupId, int loanId, CancellationToken ct = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            if (!await db.Loans.AnyAsync(l => l.LoanId == loanId && l.BillingGroupId == groupId, ct))
                throw new ValidationException("That loan isn't in this billing group.");
        return await CreateAsync(loanId, null, ct);
    }

    /// <summary>Puts the group, and with it every loan in it, on ACH with these bank details (Q-13 discount on each loan).</summary>
    public async Task SignUpAchAsync(int groupId, byte[] rowVersion, string routingNumber, string accountNumber, string accountType = BankAccountTypes.Checking, CancellationToken ct = default)
    {
        routingNumber = routingNumber.Trim();
        accountNumber = accountNumber.Trim();
        var problems = new List<string>();
        if (!BankNumbers.IsValidRoutingNumber(routingNumber)) problems.Add("Routing number isn't a valid 9-digit ABA routing number.");
        if (!BankNumbers.IsValidAccountNumber(accountNumber)) problems.Add("Account number must be 4 to 17 digits.");
        if (!BankAccountTypes.All.Contains(accountType)) problems.Add("Choose checking or savings.");
        EntityEditing.ThrowIfAny(problems);

        await ChangeAchAsync(groupId, rowVersion, async (db, group, loans) =>
        {
            group.PaymentMethod = PaymentMethods.Ach;
            group.AchRoutingNumber = routingNumber;
            group.AchAccountNumber = protector.Protect(accountNumber);
            group.AchAccountType = accountType;
            group.AchPrenoteDate = null; // new or changed details: tested (prenoted) again when the lender sends prenotes
            var discount = await db.Lenders.Where(l => l.LenderId == group.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            foreach (var loan in loans) LoanAch.SignUp(db, business.Today, loan, discount, group.AchRoutingNumber, group.AchAccountNumber, accountType);
        }, ct);
    }

    /// <summary>Takes the group and its loans off ACH: paper billing, the discount put back on each loan.</summary>
    public Task LeaveAchAsync(int groupId, byte[] rowVersion, CancellationToken ct = default) =>
        ChangeAchAsync(groupId, rowVersion, (db, group, loans) =>
        {
            if (group.PaymentMethod != PaymentMethods.Ach) throw new ValidationException("This billing group isn't on ACH.");
            group.PaymentMethod = PaymentMethods.PaperBill;
            group.AchRoutingNumber = null;
            group.AchAccountNumber = null;
            group.AchAccountType = BankAccountTypes.Checking;
            group.AchPrenoteDate = null;
            loans.ForEach(l => LoanAch.Leave(db, business.Today, l));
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
        using (allowances.Allow([.. LoanAch.GroupCopiedFields, new FieldKey(nameof(BillingGroup), nameof(BillingGroup.AchAccountType)), new FieldKey(nameof(BillingGroup), nameof(BillingGroup.AchPrenoteDate))]))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// Why <paramref name="loan"/> can't join <paramref name="group"/> (docs/02-data-model.md, "Joining and leaving a group"):
    /// active, not in another group, the group's borrower, lender and due day (now and in its future terms), the same ACH pull
    /// day as the group's other loans, and room for it.
    /// </summary>
    internal static async Task<List<string>> JoinProblemsAsync(SlsDbContext db, BillingGroup group, Loan loan, CancellationToken ct)
    {
        var problems = new List<string>();
        if (loan.BillingGroupId == group.BillingGroupId) return [$"Loan {loan.LoanNumber} is already in this group."];
        if (loan.LoanStatus != LoanStatuses.Active) problems.Add($"It's {loan.LoanStatus}. Only active loans can be grouped.");
        if (loan.LenderId != group.LenderId) problems.Add("It belongs to a different lender. Each lender has its own ACH file, so a group has one lender.");
        var isBorrower = await db.LoanParties.AnyAsync(p => p.LoanId == loan.LoanId && p.Role == PartyRoles.Borrower && p.PersonId == group.PersonId, ct);
        if (!isBorrower) problems.Add("The group's borrower isn't this loan's borrower.");
        var members = await db.Loans.AsNoTracking().Where(l => l.BillingGroupId == group.BillingGroupId && l.LoanStatus == LoanStatuses.Active && l.LoanId != loan.LoanId)
            .Select(l => new { l.LoanNumber, l.PaymentDueDay, l.Program.AchDebitDaysBeforeDue, l.Program.BillDaysBeforeDue }).ToListAsync(ct);
        // A loan alone in its group moves its own due day along its schedule (Q-106), so the group's day is its loans' day now.
        var groupDay = members.Count > 0 ? members[0].PaymentDueDay ?? group.PaymentDueDay : group.PaymentDueDay;
        if (loan.PaymentDueDay != groupDay)
            problems.Add($"It's due on day {loan.PaymentDueDay}; the group's loans are due on day {groupDay}. Change its payment terms first.");
        else if (FutureDueDayProblem(await ScheduleAsync(db, loan.LoanId, ct), loan.LoanNumber, loan.NextPaymentDueDate.Value, groupDay) is { } dayProblem) problems.Add(dayProblem);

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
                views.Add(new(piece.LoanId, piece.LoanNumber, piece.Weight, 0m, 0m, 0m, 0m, piece.NextDue, piece.NextDue, false));
                continue;
            }
            await using var scratch = await dbFactory.CreateDbContextAsync(ct); // never saved
            var ledger = (await LoanLedger.LoadAsync(scratch, piece.LoanId, effectiveDate, ct))!;
            var payment = NewPiece(piece.LoanId, effectiveDate, PaymentSources.Check, code, group: null);
            Apply(ledger, payment, piece.Amount);
            views.Add(new(piece.LoanId, piece.LoanNumber, piece.Weight, piece.Amount, payment.InterestAmount, payment.LateFeeAmount + payment.ReturnedFeeAmount + payment.SkipTraceFeeAmount, payment.PrincipalAmount,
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

    /// <summary>
    /// The loan that carries the returned payment fee when a group payment is reversed as Returned, and the fee (the program's amount), or (null, 0) when
    /// no fee can be charged: the loan with the biggest piece, a tie going to the loan opened first, then the lowest loan number.
    /// </summary>
    public async Task<(string? LoanNumber, decimal Fee)> ReturnedFeeOfferAsync(int groupPaymentId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var carrier = await FeeCarrierAsync(db, groupPaymentId, ct);
        if (carrier is null) return (null, 0m);
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == carrier.LoanTypeCode, ct);
        return (carrier.LoanNumber, LoanFeeService.AmountFor(LoanFeeTypes.Returned, program));
    }

    private sealed record Carrier(int PaymentId, int LoanId, string LoanNumber, string LoanTypeCode);

    private static async Task<Carrier?> FeeCarrierAsync(SlsDbContext db, int groupPaymentId, CancellationToken ct)
    {
        var pieces = await db.Payments.AsNoTracking().Where(p => p.GroupPaymentId == groupPaymentId && !p.IsReversed)
            .Select(p => new { p.PaymentId, p.LoanId, p.Loan.LoanNumber, p.Loan.LoanTypeCode, p.Loan.LoanOpenDate, p.TotalAmount }).ToListAsync(ct);
        var best = pieces.OrderByDescending(p => p.TotalAmount).ThenBy(p => p.LoanOpenDate).ThenBy(p => p.LoanNumber, StringComparer.Ordinal).FirstOrDefault();
        return best is null ? null : new Carrier(best.PaymentId, best.LoanId, best.LoanNumber, best.LoanTypeCode);
    }

    /// <summary>Reverses a group payment: every loan's piece, saved together. An ACH return does the same.</summary>
    /// <param name="reason">Why (Q-137), one of <see cref="ReversalReasons"/>; Other when not given. Saved on every piece.</param>
    /// <param name="chargeReturnedFee">Only with the reason Returned: also charge one returned payment fee for the whole group payment, on the loan with the biggest piece. Needs Loan Fee › Add new records.</param>
    public async Task ReversePaymentAsync(int groupPaymentId, byte[] rowVersion, string? reason = null, bool chargeReturnedFee = false, string? achReturnCode = null, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(GroupPayment), nameof(GroupPayment.IsReversed))) throw new FieldPermissionException(["update Group Payment › Is Reversed"]);
        if (!set.CanUpdate(nameof(Payment), nameof(Payment.IsReversed))) throw new FieldPermissionException(["update Payment › Is Reversed"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var groupPayment = await db.GroupPayments.SingleOrDefaultAsync(g => g.GroupPaymentId == groupPaymentId, ct)
            ?? throw new ValidationException("This group payment isn't on file.");
        if (groupPayment.IsReversed) throw new ValidationException("This group payment has already been reversed.");
        db.Entry(groupPayment).Property(g => g.RowVersion).OriginalValue = rowVersion;

        var why = string.IsNullOrWhiteSpace(reason) ? ReversalReasons.Other : reason.Trim();
        if (!ReversalReasons.All.Contains(why)) throw new ValidationException("Choose why the payment is being reversed.");
        if (chargeReturnedFee && why != ReversalReasons.Returned) throw new ValidationException("The returned payment fee can only be charged when the reason is Returned.");
        Carrier? carrier = null;
        decimal fee = 0m;
        if (chargeReturnedFee)
        {
            if (!set.CanCreate(nameof(LoanFee))) throw new FieldPermissionException(["charge a returned payment fee (Loan Fee › Add new records)"]);
            carrier = await FeeCarrierAsync(db, groupPaymentId, ct) ?? throw new ValidationException("This group payment has no piece left to reverse.");
            var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == carrier.LoanTypeCode, ct);
            fee = LoanFeeService.AmountFor(LoanFeeTypes.Returned, program);
            if (fee <= 0m) throw new ValidationException($"Loan {carrier.LoanNumber}'s program doesn't charge a returned payment fee.");
        }

        var pieces = await db.Payments.AsNoTracking().Where(p => p.GroupPaymentId == groupPaymentId && !p.IsReversed)
            .Select(p => new { p.PaymentId, p.LoanId, p.EffectiveDate }).ToListAsync(ct);
        foreach (var piece in pieces)
        {
            var ledger = (await LoanLedger.LoadAsync(db, piece.LoanId, piece.EffectiveDate, ct))!;
            var payment = await db.Payments.SingleAsync(p => p.PaymentId == piece.PaymentId, ct); // the row the ledger loaded
            payment.ReversalReason = why;
            payment.AchReturnCode = achReturnCode;
            ledger.Recalculate(piece.EffectiveDate, add: null, reverse: payment, business.Today);
            ledger.WriteJournal(accrualRunId: null);
            if (carrier is not null && piece.PaymentId == carrier.PaymentId)
                LoanFeeService.Add(db, ledger.Loan, LoanFeeTypes.Returned, fee, business.Today,
                    $"Group payment {groupPaymentId} was returned (this loan's piece of {payment.TotalAmount:C} was the biggest)", payment.PaymentId);
        }
        groupPayment.IsReversed = true;
        groupPayment.AchReturnCode = achReturnCode;
        using (allowances.Allow(LoanLedger.ChangedFields))
        using (allowances.Allow(LoanFeeService.FeeChanges))
        using (allowances.Allow([new FieldKey(nameof(GroupPayment), nameof(GroupPayment.AchReturnCode))]))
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
            .Select(p => new { p.GroupPaymentId, p.LoanId, p.Loan.LoanNumber, p.InterestAmount, p.LateFeeAmount, p.ReturnedFeeAmount, p.SkipTraceFeeAmount, p.PrincipalAmount, p.DueDateBefore, p.DueDateAfter })
            .ToListAsync(ct);
        return payments.Select(g => new GroupPaymentView(g, pieces.Where(p => p.GroupPaymentId == g.GroupPaymentId).OrderBy(p => p.LoanNumber)
            .Select(p => new GroupPieceView(p.LoanId, p.LoanNumber, 0m, p.InterestAmount + p.LateFeeAmount + p.ReturnedFeeAmount + p.SkipTraceFeeAmount + p.PrincipalAmount, p.InterestAmount,
                p.LateFeeAmount + p.ReturnedFeeAmount + p.SkipTraceFeeAmount, p.PrincipalAmount, p.DueDateBefore, p.DueDateAfter, false)).ToList())).ToList();
    }

    private sealed record PlannedPiece(int LoanId, string LoanNumber, decimal Weight, DateOnly NextDue, decimal Amount);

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

        var scheduled = new Dictionary<int, decimal>();
        var limits = new Dictionary<int, decimal>();
        for (var i = 0; i < loans.Count; i++)
        {
            await using var scratch = await dbFactory.CreateDbContextAsync(ct); // LimitOn changes the loan; never saved
            var ledger = (await LoanLedger.LoadAsync(scratch, loans[i].LoanId, effectiveDate, ct))!;
            scheduled[loans[i].LoanId] = ledger.ScheduledPayment; // before LimitOn rewinds the due date
            limits[loans[i].LoanId] = ledger.LimitOn(effectiveDate, code?.ApplicationMethod ?? ApplicationMethods.Standard);
        }
        // Q-106: split by what each loan was billed on the group's latest bill, else by scheduled payment.
        var weights = await WeightsAsync(db, groupId, scheduled, effectiveDate, ct);
        var shares = loans.Select((l, i) => new GroupSplit.Share(l.LoanId, weights[l.LoanId].Weight, limits[l.LoanId], i)).ToList();

        IReadOnlyList<(int LoanId, decimal Amount)> split;
        try { split = GroupSplit.Split(amount, shares); }
        catch (ArgumentException ex)
        {
            throw new ValidationException(code is null || code.ApplicationMethod == ApplicationMethods.Standard
                ? ex.Message + " Payments can't be more than the payoff (Q-63)."
                : ex.Message + $" Payment code {code.ApplicationCode} puts it all on {ApplicationMethods.Describe(code.ApplicationMethod).ToLowerInvariant()}, so it can't be more than that (Q-91).");
        }
        return (split.Select((s, i) => new PlannedPiece(s.LoanId, loans[i].LoanNumber, weights[s.LoanId].Weight, loans[i].NextPaymentDueDate.Value, s.Amount)).ToList(), code);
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
