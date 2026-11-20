using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record LoanSearch(string? LoanNumber, string? SourceLoanId, string? BorrowerAccountNumber, string? BorrowerName, string? Status)
{
    public bool IsEmpty => new[] { LoanNumber, SourceLoanId, BorrowerAccountNumber, BorrowerName, Status }.All(string.IsNullOrWhiteSpace);
}

public sealed record LoanSummary(
    int LoanId, string LoanNumber, string SourceLoanId, string LoanTypeCode, string LoanStatus,
    string? BorrowerName, string? BorrowerAccountNumber, decimal PrincipalBalance, DateOnly? NextPaymentDueDate, int DaysPastDue);

/// <param name="IdentityTheft">The person's identity theft status when it covers this loan (Q-78), else null.</param>
public sealed record LoanPartyView(int LoanPartyId, int PersonId, string AccountNumber, string Name, string Role, byte Sequence, string? IdentityTheft);

public sealed record LoanDetail(
    Loan Loan, string LenderCode, string LenderName, decimal LenderAchDiscount, string ProgramName, bool ZeroRateAllowed,
    string? ScheduleLabel, IReadOnlyList<LoanPartyView> Parties, IReadOnlyList<Payment> RecentPayments,
    byte? GroupNumber = null, bool GroupShared = false);

/// <summary>The Loans page (docs/05-website-pages.md), including ACH sign-up (Q-13).</summary>
public class LoanService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    SaveAllowances allowances, TimeProvider clock)
{
    public const int MaxResults = 200;
    public const int RecentPaymentCount = 10;

    public async Task<List<LoanSummary>> SearchAsync(LoanSearch s, CancellationToken ct = default)
    {
        if (s.IsEmpty) throw new ValidationException("Enter at least one thing to search by.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Loans.AsNoTracking();
        if (Trim(s.LoanNumber) is { } number) query = query.Where(l => l.LoanNumber == number);
        if (Trim(s.SourceLoanId) is { } source) query = query.Where(l => l.SourceLoanId == source);
        if (Trim(s.Status) is { } status) query = query.Where(l => l.LoanStatus == status);
        if (Trim(s.BorrowerAccountNumber) is { } account)
            query = query.Where(l => l.Parties.Any(p => p.Role == PartyRoles.Borrower && p.Person.AccountNumber == account));
        if (Trim(s.BorrowerName) is { } name)
            query = query.Where(l => l.Parties.Any(p => p.Role == PartyRoles.Borrower && (p.Person.LastName.StartsWith(name) || p.Person.FirstName.StartsWith(name))));

        return await query.OrderBy(l => l.LoanNumber).Take(MaxResults)
            .Select(l => new LoanSummary(l.LoanId, l.LoanNumber, l.SourceLoanId, l.LoanTypeCode, l.LoanStatus,
                l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.FirstName + " " + p.Person.LastName).FirstOrDefault(),
                l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.AccountNumber).FirstOrDefault(),
                l.PrincipalBalance, l.NextPaymentDueDate, l.DaysPastDue))
            .ToListAsync(ct);
    }

    public async Task<LoanDetail?> GetAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Include(l => l.CurrentPaymentTerm).SingleOrDefaultAsync(l => l.LoanId == loanId, ct);
        if (loan is null) return null;

        var lender = await db.Lenders.AsNoTracking().SingleAsync(l => l.LenderId == loan.LenderId, ct);
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var schedule = loan.VariableRateScheduleId is { } id
            ? await db.VariableRateSchedules.AsNoTracking().Where(s => s.VariableRateScheduleId == id).Select(s => s.Label).SingleOrDefaultAsync(ct)
            : null;
        var parties = await db.LoanParties.AsNoTracking().Where(p => p.LoanId == loanId)
            .OrderBy(p => p.Role == PartyRoles.Borrower ? 0 : p.Role == PartyRoles.Cosigner ? 1 : 2).ThenBy(p => p.Sequence)
            .Select(p => new LoanPartyView(p.LoanPartyId, p.PersonId, p.Person.AccountNumber, p.Person.FirstName + " " + p.Person.LastName, p.Role, p.Sequence,
                p.IdentityTheftAffected && p.Person.IdentityTheftStatus != IdentityTheftStatuses.None ? p.Person.IdentityTheftStatus : null))
            .ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(p => p.LoanId == loanId)
            .OrderByDescending(p => p.EffectiveDate).ThenByDescending(p => p.PaymentId).Take(RecentPaymentCount).ToListAsync(ct);

        // Q-106: every loan is in a group; one that shares it with other active loans pays the group's way.
        var groupNumber = loan.BillingGroupId is { } groupId
            ? await db.BillingGroups.AsNoTracking().Where(g => g.BillingGroupId == groupId).Select(g => (byte?)g.GroupNumber).SingleOrDefaultAsync(ct)
            : null;
        return new LoanDetail(loan, lender.LenderCode, lender.LenderName, lender.AchRateDiscount, program.LoanProgramName,
            program.ZeroRateAllowed, schedule, parties, payments, groupNumber, await BillingGroupService.SharesGroupAsync(db, loan, ct));
    }

    public string? MaskedAchAccountNumber(Loan loan) =>
        loan.AchAccountNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null;

    /// <summary>Saves the fields staff may edit. Balances and due dates are view only (Q-59).</summary>
    public async Task SaveAsync(Loan edited, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == edited.LoanId, ct) ?? throw new ValidationException("This loan has been deleted.");
        var entry = db.Entry(loan);
        var statusBefore = loan.LoanStatus;
        EntityEditing.CopyEdits(entry, edited, set, isNew: false);

        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var problems = new List<string>();
        if (!LoanStatuses.All.Contains(loan.LoanStatus)) problems.Add("Choose a loan status.");
        else if (loan.LoanStatus != statusBefore && (loan.LoanStatus == LoanStatuses.Deferred || statusBefore == LoanStatuses.Deferred))
            problems.Add("A loan is deferred, and returns to repayment, through a deferment, not by changing the status.");
        if (loan.CurrentInterestRate is < 0 or >= 100) problems.Add("Interest rate must be from 0 to less than 100%.");
        else if (loan.CurrentInterestRate == 0 && !program.ZeroRateAllowed) problems.Add("This loan's program doesn't allow a 0% rate.");
        if (loan.RateType == RateTypes.Variable)
        {
            if (loan.VariableRateScheduleId is not { } id) problems.Add("A variable-rate loan needs a rate schedule.");
            else if (!await db.VariableRateSchedules.AnyAsync(s => s.VariableRateScheduleId == id, ct)) problems.Add("That rate schedule has been deleted.");
        }
        else if (loan.VariableRateScheduleId is not null) problems.Add("A fixed-rate loan doesn't use a rate schedule.");
        if (loan.LoanClosedDate < loan.LoanOpenDate) problems.Add("Closed date can't be before the open date.");
        // Q-96: loans join and leave groups on the Billing Groups page, which checks the rules; a grouped loan pays the group's way.
        if (entry.Property(l => l.BillingGroupId).IsModified) problems.Add("Add a loan to a billing group, or take it out, on the Billing Groups page.");
        if (loan.BillingGroupId is not null && new[] { nameof(Loan.PaymentMethod), nameof(Loan.AchRoutingNumber), nameof(Loan.AchAccountNumber) }
                .Any(f => entry.Property(f).IsModified))
            problems.Add("This loan is in a billing group, so its payment method and bank details follow the group.");
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        // A new status also records when it changed.
        var statusChanged = loan.LoanStatus != statusBefore;
        if (statusChanged)
        {
            loan.LoanStatusDate = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            LoanTimeline.Add(db, loan, loan.LoanStatusDate, LoanEventTypes.StatusChanged, $"Status changed from {statusBefore} to {loan.LoanStatus} by staff");
        }
        using (statusChanged ? allowances.Allow(new FieldKey(nameof(Loan), nameof(Loan.LoanStatusDate))) : null)
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// Puts the loan on ACH with these bank details (Q-13). The first time, the lender's ACH discount
    /// comes off the rate and the loan remembers how much. Already on ACH: just replaces the details.
    /// </summary>
    public async Task SignUpAchAsync(int loanId, byte[] rowVersion, string routingNumber, string accountNumber, string accountType = BankAccountTypes.Checking, CancellationToken ct = default)
    {
        routingNumber = routingNumber.Trim();
        accountNumber = accountNumber.Trim();
        var problems = new List<string>();
        if (!BankNumbers.IsValidRoutingNumber(routingNumber)) problems.Add("Routing number isn't a valid 9-digit ABA routing number.");
        if (!BankNumbers.IsValidAccountNumber(accountNumber)) problems.Add("Account number must be 4 to 17 digits.");
        if (!BankAccountTypes.All.Contains(accountType)) problems.Add("Choose checking or savings.");
        EntityEditing.ThrowIfAny(problems);

        await ChangeAchAsync(loanId, rowVersion, async (db, loan) =>
        {
            var discount = await db.Lenders.Where(l => l.LenderId == loan.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            LoanAch.SignUp(db, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), loan, discount, routingNumber, protector.Protect(accountNumber), accountType);
        }, ct);
    }

    /// <summary>Takes the loan off ACH: paper billing, bank details removed, the discount put back (Q-13).</summary>
    public Task LeaveAchAsync(int loanId, byte[] rowVersion, CancellationToken ct = default) =>
        ChangeAchAsync(loanId, rowVersion, (db, loan) =>
        {
            if (loan.PaymentMethod != PaymentMethods.Ach) throw new ValidationException("This loan isn't on ACH.");
            LoanAch.Leave(db, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), loan);
            return Task.CompletedTask;
        }, ct);

    /// <summary>
    /// Signing up for or leaving ACH needs Update on the payment method and bank details; the rate and
    /// the remembered discount then change with it, even for staff who can't edit the rate itself.
    /// </summary>
    private async Task ChangeAchAsync(int loanId, byte[] rowVersion, Func<SlsDbContext, Loan, Task> change, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        var needed = new[] { nameof(Loan.PaymentMethod), nameof(Loan.AchRoutingNumber), nameof(Loan.AchAccountNumber) };
        if (needed.FirstOrDefault(f => !set.CanUpdate(nameof(Loan), f)) is { } missing)
            throw new FieldPermissionException([$"update Loan › {FieldCatalog.Humanize(missing)}"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("This loan has been deleted.");
        db.Entry(loan).Property(l => l.RowVersion).OriginalValue = rowVersion;
        if (await BillingGroupService.SharesGroupAsync(db, loan, ct))
        {
            var number = await db.BillingGroups.Where(g => g.BillingGroupId == loan.BillingGroupId).Select(g => g.GroupNumber).SingleAsync(ct);
            throw new ValidationException($"This loan is billed together with other loans in billing group {number}, so it pays the group's way. Change the group's ACH on the Billing Groups page, or move the loan to a group of its own first.");
        }
        await change(db, loan);
        await BillingGroupService.SyncSoloGroupAsync(db, loan, ct); // alone in its group (Q-106): the group follows the loan
        using (allowances.Allow([.. LoanAch.RateFields, .. BillingGroupService.SoloGroupFields]))
            await EntityEditing.SaveAsync(db, ct);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
