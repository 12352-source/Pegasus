using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record DefermentLine(
    int LoanDefermentId, string DefermentTypeCode, string TypeDescription, DateOnly StartDate, DateOnly ExpectedEndDate, DateOnly? EndDate,
    string Status, bool IsRestrictedType, string? Note, byte[] RowVersion, bool CanUndo = false)
{
    public DateOnly RepaymentStarts => DefermentRules.RepaymentStarts(ExpectedEndDate);
}

/// <summary>A deferment type staff can pick for a loan: active, and allowed by its program.</summary>
public sealed record DefermentChoice(string Code, string Description, bool NeedsSpecialPermission);

/// <summary>
/// Putting a loan into deferment, and moving or ending a deferment (docs/02-data-model.md, "Deferments after repayment has begun", R-80 – R-82, Q-133, Q-135).
/// The Deferment panel on the Loans page. The nightly deferment run does the rest: pending terms, the disclosure and starting repayment.
/// </summary>
public class DefermentService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    public const int MaxNoteLength = 500;

    /// <summary>What deferring a loan and ending a deferment change on the loan and its terms: the system makes these changes, not the person.</summary>
    private static readonly FieldKey[] LoanChanges =
    [
        .. new[]
        {
            nameof(Loan.LoanStatus), nameof(Loan.LoanStatusDate), nameof(Loan.NextPaymentDueDate), nameof(Loan.PaymentDueDay),
            nameof(Loan.CurrentPaymentTermId), nameof(Loan.PartialPaymentAmount), nameof(Loan.RepaymentTriggerDate),
        }.Select(f => new FieldKey(nameof(Loan), f)),
        new FieldKey(nameof(PaymentTerm), nameof(PaymentTerm.NumberOfPayments)),
        new FieldKey(nameof(LoanDeferment), nameof(LoanDeferment.Note)), // the system adds a line when a deferment is moved or undone
    ];

    public async Task<List<DefermentLine>> ListAsync(int loanId, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(nameof(LoanDeferment), nameof(LoanDeferment.ExpectedEndDate))) throw new FieldPermissionException(["view deferments"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanDeferments.AsNoTracking().Where(d => d.LoanId == loanId)
            .OrderByDescending(d => d.StartDate).ThenByDescending(d => d.LoanDefermentId)
            .Select(d => new DefermentLine(d.LoanDefermentId, d.DefermentTypeCode, d.DefermentType.Description, d.StartDate, d.ExpectedEndDate, d.EndDate,
                d.Status, d.IsRestrictedType, d.Note, d.RowVersion, d.Status == DefermentStatuses.Open && d.PriorNextPaymentDueDate != null)).ToListAsync(ct);
    }

    /// <summary>The types staff can choose for this loan: active and allowed by its program.</summary>
    public async Task<List<DefermentChoice>> ChoicesAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanProgramDefermentTypes.AsNoTracking()
            .Where(a => a.DefermentType.IsActive && db.Loans.Any(l => l.LoanId == loanId && l.LoanTypeCode == a.LoanTypeCode))
            .OrderBy(a => a.DefermentTypeCode)
            .Select(a => new DefermentChoice(a.DefermentTypeCode, a.DefermentType.Description, a.DefermentType.RequiresSpecialPermission)).ToListAsync(ct);
    }

    /// <summary>
    /// Puts an active loan into deferment today (R-80): nothing is due until the day after <paramref name="expectedEndDate"/>. The loan's payment terms are
    /// kept as history, cut back to the payments already due, and their payments count toward the program's maximum; the nightly run makes new terms
    /// for when repayment resumes. Needs Add new records on Loan Deferment, and Is Restricted Type = U for a type that needs special permission.
    /// </summary>
    public async Task<int> GrantAsync(int loanId, byte[]? loanRowVersion, string typeCode, DateOnly expectedEndDate, string? note, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(LoanDeferment))) throw new FieldPermissionException(["add Loan Deferment records"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.Include(l => l.PaymentTerms).SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("That loan isn't on file.");
        if (loanRowVersion is not null) db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;

        var problems = new List<string>();
        if (loan.LoanStatus == LoanStatuses.Deferred) problems.Add("This loan is already deferred. Move or end that deferment instead.");
        else if (loan.LoanStatus != LoanStatuses.Active) problems.Add($"This loan is {loan.LoanStatus}. Only an active loan can be deferred.");

        var type = await db.DefermentTypes.AsNoTracking().SingleOrDefaultAsync(t => t.DefermentTypeCode == typeCode, ct);
        if (type is null || !type.IsActive) problems.Add("Choose an active deferment type.");
        else if (!await db.LoanProgramDefermentTypes.AnyAsync(a => a.LoanTypeCode == loan.LoanTypeCode && a.DefermentTypeCode == typeCode, ct))
            problems.Add($"This loan's program doesn't allow {typeCode} deferments.");
        else if (type.RequiresSpecialPermission && !set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.IsRestrictedType)))
            throw new FieldPermissionException([$"grant a {type.Description} deferment (Loan Deferment › Is Restricted Type)"]);

        var today = business.Today;
        if (expectedEndDate < today) problems.Add("The deferment can't end before today.");
        if (note?.Trim().Length > MaxNoteLength) problems.Add($"The note can be at most {MaxNoteLength} characters.");
        // Open points of Q-135: a loan past due, or with queued bills, ACH debits or partial payments, is handled by staff first.
        if (loan.LoanStatus == LoanStatuses.Active && (loan.DaysPastDue > 0 || loan.AmountPastDue > 0))
            problems.Add("This loan is past due. Bring it current before deferring it.");
        EntityEditing.ThrowIfAny(problems);

        // Terms stay as history, cut back to the payments already due (those before the next due date), so the deferred months aren't scheduled
        // payments and don't count toward the program's maximum (2026-11-18). A term with nothing due yet can't be cut back to nothing.
        var nextDue = loan.NextPaymentDueDate!.Value;
        // What the loan looks like now, so undoing the deferment can put it back exactly.
        var prior = (nextDue, loan.PartialPaymentAmount, loan.CurrentPaymentTermId, Counts: string.Join(';', loan.PaymentTerms.Select(t => $"{t.PaymentTermId}={t.NumberOfPayments}")));
        var schedule = RepaymentSchedule.Build(loan.PaymentTerms.Select(TermPlan.Step));
        foreach (var term in loan.PaymentTerms.Where(t => !schedule.Replaced.Contains(t.PaymentTermId)))
        {
            var kept = schedule.Payments.Count(p => p.TermId == term.PaymentTermId && p.DueDate < nextDue);
            if (kept == 0)
                throw new ValidationException($"The payment term starting {term.FirstPaymentDueDate:yyyy-MM-dd} has no payments due yet, so the loan can't be deferred until it does "
                    + "(or change that term on the Payment Terms page first).");
            term.NumberOfPayments = Math.Min(term.NumberOfPayments, kept);
        }

        loan.LoanStatus = LoanStatuses.Deferred;
        loan.LoanStatusDate = today;
        loan.NextPaymentDueDate = null;
        loan.PaymentDueDay = null;
        loan.CurrentPaymentTermId = null;
        loan.PartialPaymentAmount = 0m; // only a counter toward the due date; money is never held
        loan.RepaymentTriggerDate = DefermentRules.RepaymentStarts(expectedEndDate);
        var deferment = new LoanDeferment
        {
            LoanId = loan.LoanId, DefermentTypeCode = typeCode, StartDate = today, ExpectedEndDate = expectedEndDate, Status = DefermentStatuses.Open,
            IsRestrictedType = type!.RequiresSpecialPermission, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            PriorNextPaymentDueDate = prior.nextDue, PriorPartialPaymentAmount = prior.PartialPaymentAmount, PriorCurrentPaymentTermId = prior.CurrentPaymentTermId,
            PriorTermCounts = prior.Counts.Length <= 500 ? prior.Counts : null,
        };
        db.LoanDeferments.Add(deferment);
        using (allowances.Allow(LoanChanges))
            await EntityEditing.SaveAsync(db, ct);
        return deferment.LoanDefermentId;
    }

    /// <summary>
    /// Moves or ends a deferment (Q-133): the new last day, with a reason. Repayment starts the day after. Pending terms already made for the old date are
    /// removed (needs Delete records on Payment Term), and the nightly run makes them again for the new date, with a new disclosure.
    /// Needs <c>Loan Deferment › Expected End Date</c> = U.
    /// </summary>
    public async Task ChangeEndAsync(int defermentId, byte[] rowVersion, DateOnly newExpectedEnd, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.ExpectedEndDate))) throw new FieldPermissionException(["change a deferment's end date"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var deferment = await db.LoanDeferments.Include(d => d.Loan).ThenInclude(l => l.PaymentTerms).SingleOrDefaultAsync(d => d.LoanDefermentId == defermentId, ct)
            ?? throw new ValidationException("That deferment isn't on file.");
        db.Entry(deferment).Property(d => d.RowVersion).OriginalValue = rowVersion;

        var problems = new List<string>();
        if (deferment.Status != DefermentStatuses.Open) problems.Add("Only an open deferment can be moved or ended.");
        if (string.IsNullOrWhiteSpace(reason)) problems.Add("Enter a reason.");
        else if (reason.Trim().Length > MaxNoteLength) problems.Add($"The reason can be at most {MaxNoteLength} characters.");
        if (newExpectedEnd < deferment.StartDate) problems.Add($"The deferment can't end before it started ({deferment.StartDate:yyyy-MM-dd}).");
        EntityEditing.ThrowIfAny(problems);
        if (newExpectedEnd == deferment.ExpectedEndDate) return;

        var pending = deferment.Loan.PaymentTerms.Where(t => t.FirstPaymentDueDate >= deferment.StartDate).ToList();
        if (pending.Count > 0)
        {
            if (!set.CanDelete(nameof(PaymentTerm))) throw new FieldPermissionException(["delete the pending payment terms (Payment Term › Delete records) that the new date replaces"]);
            db.PaymentTerms.RemoveRange(pending);
        }
        var old = deferment.ExpectedEndDate;
        deferment.ExpectedEndDate = newExpectedEnd;
        deferment.Loan.RepaymentTriggerDate = DefermentRules.RepaymentStarts(newExpectedEnd);
        var line = $"End moved from {old:yyyy-MM-dd} to {newExpectedEnd:yyyy-MM-dd} on {business.Today:yyyy-MM-dd}: {reason!.Trim()}";
        deferment.Note = string.IsNullOrEmpty(deferment.Note) ? line : $"{deferment.Note}\n{line}";
        if (deferment.Note.Length > 2000) deferment.Note = deferment.Note[^2000..];
        using (allowances.Allow(LoanChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// "Oops, I messed up": undoes a deferment that hasn't ended, putting the loan back as it was before it was deferred (due date, current term, the terms' payment counts).
    /// Only for a loan that was in repayment (one loaded deferred has nothing to go back to: move or end its deferment). Refused if the due date it would go back to
    /// has already passed, because the loan would then be late through no fault of the borrower. Pending terms made meanwhile are deleted (needs <c>Payment Term › Delete
    /// records</c>). The deferment is kept, marked CANCELLED with the reason. Needs <c>Loan Deferment › Status</c> = U.
    /// </summary>
    public async Task CancelAsync(int defermentId, byte[] rowVersion, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.Status))) throw new FieldPermissionException(["undo a deferment (Loan Deferment › Status)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var deferment = await db.LoanDeferments.Include(d => d.Loan).ThenInclude(l => l.PaymentTerms).SingleOrDefaultAsync(d => d.LoanDefermentId == defermentId, ct)
            ?? throw new ValidationException("That deferment isn't on file.");
        db.Entry(deferment).Property(d => d.RowVersion).OriginalValue = rowVersion;
        var loan = deferment.Loan;

        var problems = new List<string>();
        if (deferment.Status != DefermentStatuses.Open || loan.LoanStatus != LoanStatuses.Deferred) problems.Add("Only a deferment that is still open can be undone. Once repayment has started, use the Payment Terms page.");
        else if (deferment.PriorNextPaymentDueDate is not { } priorDue)
            problems.Add("This loan was loaded deferred, so there is nothing to go back to. Move or end the deferment instead.");
        else if (priorDue < business.Today)
            problems.Add($"Undoing it would put the next payment back to {priorDue:yyyy-MM-dd}, which has passed, and the loan would be late. Move or end the deferment instead, "
                + "or ask a manager.");
        if (string.IsNullOrWhiteSpace(reason)) problems.Add("Enter a reason.");
        else if (reason.Trim().Length > MaxNoteLength) problems.Add($"The reason can be at most {MaxNoteLength} characters.");
        EntityEditing.ThrowIfAny(problems);

        var pending = loan.PaymentTerms.Where(t => t.FirstPaymentDueDate >= deferment.StartDate).ToList();
        if (pending.Count > 0)
        {
            if (!set.CanDelete(nameof(PaymentTerm))) throw new FieldPermissionException(["delete the pending payment terms (Payment Term › Delete records) made for this deferment"]);
            db.PaymentTerms.RemoveRange(pending);
        }
        // The terms' payment counts as they were.
        foreach (var part in (deferment.PriorTermCounts ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=');
            if (pair.Length == 2 && int.TryParse(pair[0], out var termId) && int.TryParse(pair[1], out var count) && loan.PaymentTerms.FirstOrDefault(t => t.PaymentTermId == termId) is { } term)
                term.NumberOfPayments = count;
        }
        var due = deferment.PriorNextPaymentDueDate!.Value;
        loan.LoanStatus = LoanStatuses.Active;
        loan.LoanStatusDate = business.Today;
        loan.NextPaymentDueDate = due;
        loan.PaymentDueDay = (byte)due.Day;
        loan.CurrentPaymentTermId = deferment.PriorCurrentPaymentTermId;
        loan.PartialPaymentAmount = deferment.PriorPartialPaymentAmount;
        loan.RepaymentTriggerDate = null;
        deferment.Status = DefermentStatuses.Cancelled;
        var line = $"Undone on {business.Today:yyyy-MM-dd}: {reason!.Trim()}";
        deferment.Note = string.IsNullOrEmpty(deferment.Note) ? line : $"{deferment.Note}\n{line}";
        if (deferment.Note.Length > 2000) deferment.Note = deferment.Note[^2000..];
        using (allowances.Allow(LoanChanges))
            await EntityEditing.SaveAsync(db, ct);
    }
}
