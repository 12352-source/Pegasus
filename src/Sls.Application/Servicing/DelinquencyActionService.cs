using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record CallPhone(string RoleCode, string Name, string Number, string PhoneType, bool IsPrimary);

/// <summary>One call waiting in the queue (docs/02-data-model.md, "Call queue").</summary>
public sealed record CallQueueItem(int ActionId, byte[] RowVersion, int LoanId, string LoanNumber, string LenderCode, string BorrowerName, string BorrowerAccountNumber,
    int StepDaysLate, int DaysPastDue, decimal AmountPastDue, DateOnly TriggeredDate, int AttemptCount, string? Notes, IReadOnlyList<CallPhone> Phones);

/// <summary>One late-schedule action, for the Delinquency Actions page and a loan's Delinquency tab.</summary>
public sealed record ActionRow(int ActionId, int LoanId, string LoanNumber, string BorrowerName, string ActionCode, int DaysLate, DateOnly TriggeredDate,
    string Status, string? Outcome, DateOnly? CompletedDate, string? CompletedBy, int AttemptCount, bool CountsAsFired, string? Notes);

/// <summary>
/// The Call Queue, Delinquency Actions page and a loan's Delinquency tab (docs/05-website-pages.md; docs/02-data-model.md "Call queue", Q-87, Q-150).
/// Lists are read-only; the one thing staff change is a call's outcome, recorded here.
/// </summary>
public class DelinquencyActionService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    public const string PageName = "Delinquency Actions";
    public const int MaxResults = 500;
    public static readonly string[] CallOutcomes = ["CONTACTED", "LEFT_MSG", "NO_ANSWER", "BAD_NUMBER"];

    public static string DescribeOutcome(string? outcome) => outcome switch
    {
        "CONTACTED" => "Spoke with the borrower",
        "LEFT_MSG" => "Left a message",
        "NO_ANSWER" => "No answer",
        "BAD_NUMBER" => "Bad number",
        "SENT" => "Sent",
        "BOUNCED" => "Bounced",
        null => "",
        _ => outcome,
    };

    /// <summary>Pending calls, oldest first, for active loans without an open or confirmed identity theft claim (Q-78).</summary>
    public async Task<List<CallQueueItem>> QueueAsync(string? loanNumber = null, CancellationToken ct = default)
    {
        await RequireViewAsync("see the call queue", ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.LoanDelinquencyActions.AsNoTracking().Where(a => a.ActionCode == DelinquencyActionCodes.Call && a.Status == DelinquencyActionStatuses.Pending
            && a.CountsAsFired && a.Loan.LoanStatus == LoanStatuses.Active
            && !a.Loan.Parties.Any(p => p.IdentityTheftAffected && (p.Person.IdentityTheftStatus == IdentityTheftStatuses.Claimed || p.Person.IdentityTheftStatus == IdentityTheftStatuses.Confirmed)));
        if (!string.IsNullOrWhiteSpace(loanNumber)) query = query.Where(a => a.Loan.LoanNumber == loanNumber.Trim());
        var rows = await query.OrderBy(a => a.TriggeredDate).ThenByDescending(a => a.DaysLateWhenTriggered).ThenBy(a => a.LoanDelinquencyActionId).Take(MaxResults)
            .Select(a => new
            {
                a.LoanDelinquencyActionId, a.RowVersion, a.LoanId, a.Loan.LoanNumber, LenderCode = a.Loan.Lender.LenderCode, a.DelinquencyStep.DaysLate,
                a.Loan.DaysPastDue, a.Loan.AmountPastDue, a.TriggeredDate, a.AttemptCount, a.Notes,
                People = a.Loan.Parties.Where(p => p.Role == PartyRoles.Borrower || p.Role == PartyRoles.Cosigner)
                    .Select(p => new { p.Role, p.Person.FirstName, p.Person.LastName, p.Person.AccountNumber, Phones = p.Person.Phones.Select(x => new { x.PhoneNumber, x.PhoneType, x.IsPrimary }).ToList() }).ToList(),
            }).ToListAsync(ct);
        return rows.Select(r =>
        {
            var borrower = r.People.FirstOrDefault(p => p.Role == PartyRoles.Borrower);
            var phones = r.People.OrderBy(p => p.Role) // the borrower's numbers first, the primary one first
                .SelectMany(p => p.Phones.OrderByDescending(x => x.IsPrimary).Select(x => new CallPhone(p.Role, $"{p.FirstName} {p.LastName}", x.PhoneNumber, x.PhoneType, x.IsPrimary))).ToList();
            return new CallQueueItem(r.LoanDelinquencyActionId, r.RowVersion, r.LoanId, r.LoanNumber, r.LenderCode,
                borrower is null ? "" : $"{borrower.FirstName} {borrower.LastName}", borrower?.AccountNumber ?? "", r.DaysLate, r.DaysPastDue, r.AmountPastDue,
                r.TriggeredDate, r.AttemptCount, r.Notes, phones);
        }).ToList();
    }

    /// <summary>
    /// Records what happened on a call (Q-87): spoke with them or left a message finishes it; no answer puts it back in the queue once, the
    /// next night; a bad number is not tried again, so staff fix the number. Needs update access to the action's Status and Outcome.
    /// </summary>
    public async Task RecordCallAsync(int actionId, byte[] rowVersion, string outcome, string? notes, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Status)) || !set.CanUpdate(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Outcome)))
            throw new FieldPermissionException(["record call outcomes (Delinquency Action › Status and Outcome)"]);
        if (!CallOutcomes.Contains(outcome)) throw new ValidationException("Choose what happened on the call.");
        var text = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (text is { Length: > 500 }) throw new ValidationException("Notes can be at most 500 characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var action = await db.LoanDelinquencyActions.SingleOrDefaultAsync(a => a.LoanDelinquencyActionId == actionId, ct)
            ?? throw new ValidationException("This call is no longer on file.");
        if (action.ActionCode != DelinquencyActionCodes.Call) throw new ValidationException("Only call steps are recorded here.");
        if (action.Status != DelinquencyActionStatuses.Pending)
            throw new ValidationException(action.Status == DelinquencyActionStatuses.Cancelled
                ? "This call was cancelled because the loan caught up." : "This call has already been recorded.");
        db.Entry(action).Property(a => a.RowVersion).OriginalValue = rowVersion;

        var attempt = (byte)Math.Min(2, action.AttemptCount + 1);
        action.Outcome = outcome;
        action.CompletedDate = business.Today;
        action.CompletedByUserId = set.UserId;
        action.AttemptCount = outcome == "BAD_NUMBER" ? (byte)2 : attempt; // a bad number isn't tried again
        action.Status = outcome is "CONTACTED" or "LEFT_MSG" ? DelinquencyActionStatuses.Done : DelinquencyActionStatuses.Failed;
        if (text is not null) action.Notes = action.Notes is { Length: > 0 } before ? $"{before} | Attempt {attempt}: {text}" : text;
        if (action.Notes is { Length: > 1000 }) action.Notes = action.Notes[..1000];
        using (allowances.Allow(new FieldKey(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.AttemptCount)),
                   new FieldKey(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.CompletedByUserId))))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Every action (email, call, letter) matching the filters, newest first.</summary>
    public async Task<List<ActionRow>> SearchAsync(string? loanNumber, string? actionCode, string? status, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        await RequireViewAsync("see delinquency actions", ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.LoanDelinquencyActions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(loanNumber)) query = query.Where(a => a.Loan.LoanNumber == loanNumber.Trim());
        if (!string.IsNullOrWhiteSpace(actionCode)) query = query.Where(a => a.ActionCode == actionCode);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(a => a.Status == status);
        if (from is { } f) query = query.Where(a => a.TriggeredDate >= f);
        if (to is { } t) query = query.Where(a => a.TriggeredDate <= t);
        return await Rows(db, query.OrderByDescending(a => a.TriggeredDate).ThenByDescending(a => a.LoanDelinquencyActionId).Take(MaxResults), ct);
    }

    public async Task<List<ActionRow>> ForLoanAsync(int loanId, CancellationToken ct = default)
    {
        await RequireViewAsync("see delinquency actions", ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Rows(db, db.LoanDelinquencyActions.AsNoTracking().Where(a => a.LoanId == loanId).OrderByDescending(a => a.TriggeredDate).ThenByDescending(a => a.LoanDelinquencyActionId), ct);
    }

    private static async Task<List<ActionRow>> Rows(SlsDbContext db, IQueryable<LoanDelinquencyAction> query, CancellationToken ct)
    {
        var rows = await query.Select(a => new
        {
            a.LoanDelinquencyActionId, a.LoanId, a.Loan.LoanNumber, a.ActionCode, a.DelinquencyStep.DaysLate, a.TriggeredDate, a.Status, a.Outcome, a.CompletedDate,
            a.CompletedByUserId, a.AttemptCount, a.CountsAsFired, a.Notes,
            Borrower = a.Loan.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.FirstName + " " + p.Person.LastName).FirstOrDefault(),
        }).ToListAsync(ct);
        var userIds = rows.Where(r => r.CompletedByUserId != null).Select(r => r.CompletedByUserId!.Value).Distinct().ToList();
        var users = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        return rows.Select(r => new ActionRow(r.LoanDelinquencyActionId, r.LoanId, r.LoanNumber, r.Borrower ?? "", r.ActionCode, r.DaysLate, r.TriggeredDate, r.Status,
            r.Outcome, r.CompletedDate, r.CompletedByUserId is { } id ? (id == AppUser.SystemUserId ? "System" : users.GetValueOrDefault(id)) : null,
            r.AttemptCount, r.CountsAsFired, r.Notes)).ToList();
    }

    private async Task RequireViewAsync(string what, CancellationToken ct)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).CanViewPage(PageName)) throw new FieldPermissionException([what]);
    }
}
