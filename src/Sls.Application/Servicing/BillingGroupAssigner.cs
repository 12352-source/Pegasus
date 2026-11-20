using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="Assigned">Loans put in a group this time.</param>
/// <param name="Problems">Loans that couldn't be, and why. The next run tries them again.</param>
public sealed record GroupAssignmentSummary(int Assigned, IReadOnlyList<string> Problems);

/// <summary>
/// Puts every active loan in a billing group (Q-106, docs/02-data-model.md "Joining and leaving a group"). A borrower's first
/// loan goes in group 50; a later loan joins the lowest group (50-74) it fits (same lender, due day, ACH pull day and bill day,
/// room, and the same payment method), otherwise it starts the next free number. Used when a loan is loaded and by the nightly
/// billing job, so no loan is missed. It runs as the system, so it's allowed past the field permissions for exactly what it writes.
/// </summary>
public class BillingGroupAssigner(IDbContextFactory<SlsDbContext> dbFactory, ISensitiveDataProtector protector, SaveAllowances allowances)
{
    private const int Attempts = 3;

    private static readonly FieldKey[] Written =
    [
        new(nameof(BillingGroup), FieldCatalog.CreateField), new(nameof(Loan), nameof(Loan.BillingGroupId)),
        .. BillingGroupService.SoloGroupFields, // a group's due day is brought up to date when a loan joins it
    ];

    /// <summary>The lowest number from 50 to 74 the borrower doesn't have a group on. Nothing if all 25 are used.</summary>
    internal static byte? NextFreeNumber(IEnumerable<byte> used)
    {
        var taken = used.ToHashSet();
        for (var n = BillingGroup.FirstRepaymentNumber; n <= BillingGroup.LastRepaymentNumber; n++)
            if (!taken.Contains(n)) return n;
        return null;
    }

    /// <summary>A new group for the loan, taking its borrower, lender, due day, payment method and bank details (so nothing about the loan changes).</summary>
    internal static BillingGroup NewGroupFor(Loan loan, int borrowerId, byte number, string? description = null) => new()
    {
        PersonId = borrowerId, LenderId = loan.LenderId, GroupNumber = number, PaymentDueDay = loan.PaymentDueDay.Value, PaymentMethod = loan.PaymentMethod,
        AchRoutingNumber = loan.AchRoutingNumber, AchAccountNumber = loan.AchAccountNumber, AchAccountType = loan.AchAccountType, Description = description,
    };

    internal static ValidationException NoNumberLeft() => new(
        $"The borrower already has {BillingGroup.LastRepaymentNumber - BillingGroup.FirstRepaymentNumber + 1} billing groups ({BillingGroup.FirstRepaymentNumber}–{BillingGroup.LastRepaymentNumber}), the most there is room for.");

    /// <summary>Puts one loan in a group. Nothing happens for a loan that isn't active or already has one. Returns the group's id.</summary>
    public async Task<int?> AssignAsync(int loanId, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await TryAssignAsync(loanId, ct); }
            catch (DbUpdateException) when (attempt < Attempts) { } // a second loan for the same borrower took the number first: look again
        }
    }

    private async Task<int?> TryAssignAsync(int loanId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId, ct);
        if (loan is null || loan.BillingGroupId is not null || loan.LoanStatus != LoanStatuses.Active) return null;
        var borrowerId = await db.LoanParties.Where(p => p.LoanId == loanId && p.Role == PartyRoles.Borrower).Select(p => (int?)p.PersonId).FirstOrDefaultAsync(ct)
            ?? throw new ValidationException($"Loan {loan.LoanNumber} has no borrower.");

        var groups = await db.BillingGroups.AsNoTracking().Where(g => g.PersonId == borrowerId).OrderBy(g => g.GroupNumber).ToListAsync(ct);
        foreach (var group in groups.Where(g => g.LenderId == loan.LenderId && g.GroupNumber <= BillingGroup.LastRepaymentNumber && SamePayment(g, loan)))
        {
            if ((await BillingGroupService.JoinProblemsAsync(db, group, loan, ct)).Count > 0) continue;
            loan.BillingGroupId = group.BillingGroupId;
            await BillingGroupService.AlignDueDayAsync(db, group.BillingGroupId, loan.PaymentDueDay.Value, ct);
            using (allowances.Allow(Written)) await EntityEditing.SaveAsync(db, ct);
            return group.BillingGroupId;
        }

        var number = NextFreeNumber(groups.Select(g => g.GroupNumber)) ?? throw NoNumberLeft();
        var created = NewGroupFor(loan, borrowerId, number);
        db.BillingGroups.Add(created);
        loan.BillingGroup = created;
        using (allowances.Allow(Written)) await EntityEditing.SaveAsync(db, ct);
        return created.BillingGroupId;
    }

    /// <summary>
    /// A loan only joins a group paying the way it does: both on paper, or both on ACH with the same bank account. Joining a group on
    /// ACH would put the loan on ACH, and that's for staff to do on purpose (the borrower's authorization is for that account).
    /// </summary>
    private bool SamePayment(BillingGroup group, Loan loan)
    {
        if (group.PaymentMethod != loan.PaymentMethod) return false;
        if (group.PaymentMethod != PaymentMethods.Ach) return true;
        return group.AchRoutingNumber == loan.AchRoutingNumber && group.AchAccountType == loan.AchAccountType && group.AchAccountNumber is { } a && loan.AchAccountNumber is { } b
            && protector.Unprotect(a) == protector.Unprotect(b);
    }

    /// <summary>Puts every active loan that has no group in one, oldest first. Run by the nightly billing job before it makes bills.</summary>
    public async Task<GroupAssignmentSummary> AssignAllAsync(CancellationToken ct = default)
    {
        List<(int LoanId, string LoanNumber)> loans;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            loans = (await db.Loans.AsNoTracking().Where(l => l.BillingGroupId == null && l.LoanStatus == LoanStatuses.Active)
                .OrderBy(l => l.LoanOpenDate).ThenBy(l => l.LoanNumber).Select(l => new { l.LoanId, l.LoanNumber }).ToListAsync(ct))
                .Select(l => (l.LoanId, l.LoanNumber)).ToList();

        var assigned = 0;
        var problems = new List<string>();
        foreach (var (loanId, loanNumber) in loans)
        {
            try
            {
                if (await AssignAsync(loanId, ct) is not null) assigned++;
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException)
            {
                problems.Add($"Loan {loanNumber}: {(ex is DbUpdateException ? "changed by someone else during the run" : ex.Message)}");
            }
        }
        return new GroupAssignmentSummary(assigned, problems);
    }
}
