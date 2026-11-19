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

/// <summary>What the Deferment tab shows before a loan is deferred: is it past due, and the late fees owed now (Q-135 b).</summary>
public sealed record GrantPreview(bool IsPastDue, decimal LateFeesOwed);

/// <summary>What granting a deferment did (Q-135): fees waived, bills cancelled, and bills left because they also carry other loans.</summary>
public sealed record GrantResult(int LoanDefermentId, decimal LateFeesWaived, int BillsCancelled, int BillsLeft, bool WasPastDue, bool WasBackDated);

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
            nameof(Loan.DaysPastDue), nameof(Loan.AmountPastDue), nameof(Loan.DateOfFirstDelinquency),
        }.Select(f => new FieldKey(nameof(Loan), f)),
        new FieldKey(nameof(PaymentTerm), nameof(PaymentTerm.NumberOfPayments)),
        new FieldKey(nameof(LoanDeferment), nameof(LoanDeferment.Note)), // the system adds a line when a deferment is moved or undone
    ];

    /// <summary>What deferring a loan changes on bills: a cancelled bill's status and reason, and its rows' due date (Q-135 d).</summary>
    private static readonly FieldKey[] BillChanges =
    [
        new(nameof(BillingStatement), nameof(BillingStatement.PrintStatus)), new(nameof(BillingStatement), nameof(BillingStatement.HeldReason)),
        new(nameof(BillingStatementLoan), nameof(BillingStatementLoan.DueDate)),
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
    public async Task<int> GrantAsync(int loanId, byte[]? loanRowVersion, string typeCode, DateOnly expectedEndDate, string? note, DateOnly? startDate = null,
        bool waiveLateFees = false, CancellationToken ct = default) =>
        (await GrantWithSummaryAsync(loanId, loanRowVersion, typeCode, expectedEndDate, note, startDate, waiveLateFees, ct)).LoanDefermentId;

    /// <summary>What the Deferment tab tells the person before they defer: is the loan behind, and what late fees are owed (Q-135 b).</summary>
    public async Task<GrantPreview> PreviewAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId)
            .Select(l => new { l.DaysPastDue, l.AmountPastDue, Fees = l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived }).SingleOrDefaultAsync(ct);
        return loan is null ? new GrantPreview(false, 0m) : new GrantPreview(loan.DaysPastDue > 0 || loan.AmountPastDue > 0, Math.Max(0m, loan.Fees));
    }

    /// <summary>
    /// <see cref="GrantAsync"/> and a summary of what else it did. <paramref name="startDate"/> (default today) may be earlier than today only with
    /// <c>Loan Deferment › Is Back Dated</c> = U (Q-135): no earlier than the loan's open date or the day after a previous deferment's last day, and installments that
    /// would have come due from the start date on are treated as never due. A loan that is past due can be deferred only with <c>Is Granted While Past Due</c> = U (Q-135 b):
    /// it comes out of the deferment with no missed installments and no delinquency counted (the late fees stay owed unless <paramref name="waiveLateFees"/>, which also needs
    /// Add new records on Loan Late Fee Waiver). Bills and ACH debits for the deferred due dates are cancelled; the borrower's ACH stays on file and simply isn't debited.
    /// </summary>
    public async Task<GrantResult> GrantWithSummaryAsync(int loanId, byte[]? loanRowVersion, string typeCode, DateOnly expectedEndDate, string? note,
        DateOnly? startDate = null, bool waiveLateFees = false, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(LoanDeferment))) throw new FieldPermissionException(["add Loan Deferment records"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.Include(l => l.PaymentTerms).SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("That loan isn't on file.");
        if (loanRowVersion is not null) db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;

        var today = business.Today;
        var start = startDate ?? today;
        var backDated = start < today;
        var pastDue = loan.LoanStatus == LoanStatuses.Active && (loan.DaysPastDue > 0 || loan.AmountPastDue > 0);
        if (backDated && !set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.IsBackDated)))
            throw new FieldPermissionException(["back-date a deferment (Loan Deferment › Is Back Dated)"]);
        if (pastDue && !set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.IsGrantedWhilePastDue)))
            throw new FieldPermissionException(["defer a loan that is past due (Loan Deferment › Is Granted While Past Due)"]);
        if (waiveLateFees && !set.CanCreate(nameof(LoanLateFeeWaiver)))
            throw new FieldPermissionException(["waive late fees (Loan Late Fee Waiver › Add new records)"]);

        var problems = new List<string>();
        if (start > today) problems.Add("The deferment can't start after today.");
        if (backDated)
        {
            var previousEnd = await db.LoanDeferments.AsNoTracking().Where(d => d.LoanId == loanId && d.Status != DefermentStatuses.Cancelled)
                .Select(d => (DateOnly?)(d.EndDate ?? d.ExpectedEndDate)).MaxAsync(ct);
            var earliest = previousEnd is { } pe && DefermentRules.RepaymentStarts(pe) > loan.LoanOpenDate ? DefermentRules.RepaymentStarts(pe) : loan.LoanOpenDate;
            if (start < earliest)
                problems.Add($"The deferment can't start before {earliest:yyyy-MM-dd}, " + (earliest == loan.LoanOpenDate ? "the day the loan opened." : "the day after the last deferment ended."));
        }
        if (loan.LoanStatus == LoanStatuses.Deferred) problems.Add("This loan is already deferred. Move or end that deferment instead.");
        else if (loan.LoanStatus != LoanStatuses.Active) problems.Add($"This loan is {loan.LoanStatus}. Only an active loan can be deferred.");

        var type = await db.DefermentTypes.AsNoTracking().SingleOrDefaultAsync(t => t.DefermentTypeCode == typeCode, ct);
        if (type is null || !type.IsActive) problems.Add("Choose an active deferment type.");
        else if (!await db.LoanProgramDefermentTypes.AnyAsync(a => a.LoanTypeCode == loan.LoanTypeCode && a.DefermentTypeCode == typeCode, ct))
            problems.Add($"This loan's program doesn't allow {typeCode} deferments.");
        else if (type.RequiresSpecialPermission && !set.CanUpdate(nameof(LoanDeferment), nameof(LoanDeferment.IsRestrictedType)))
            throw new FieldPermissionException([$"grant a {type.Description} deferment (Loan Deferment › Is Restricted Type)"]);

        if (expectedEndDate < today) problems.Add("The deferment can't end before today.");
        if (expectedEndDate < start) problems.Add("The deferment can't end before it starts.");
        if (note?.Trim().Length > MaxNoteLength) problems.Add($"The note can be at most {MaxNoteLength} characters.");
        EntityEditing.ThrowIfAny(problems);

        // Terms stay as history, cut back to the payments that came due before the deferment, so the deferred months aren't scheduled payments and
        // don't count toward the program's maximum (2026-11-18). A payment that came due and was missed still counts (Q-135, 2026-11-19). Back-dated: only
        // payments due before the start date count. A term with nothing due yet can't be cut back to nothing.
        var nextDue = loan.NextPaymentDueDate!.Value;
        var cutoff = backDated ? start : pastDue ? today.AddDays(1) : nextDue; // payments due before this day came due
        // What the loan looks like now, so undoing the deferment can put it back exactly.
        var prior = (nextDue, loan.PartialPaymentAmount, loan.CurrentPaymentTermId, Counts: string.Join(';', loan.PaymentTerms.Select(t => $"{t.PaymentTermId}={t.NumberOfPayments}")));
        var schedule = RepaymentSchedule.Build(loan.PaymentTerms.Select(TermPlan.Step));
        foreach (var term in loan.PaymentTerms.Where(t => !schedule.Replaced.Contains(t.PaymentTermId)))
        {
            var kept = schedule.Payments.Count(p => p.TermId == term.PaymentTermId && p.DueDate < cutoff);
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
        // A deferred loan is not behind (Q-135 b): the missed installments and the delinquency are cleared, and repayment starts clean.
        var owedPastDue = loan.AmountPastDue;
        loan.DaysPastDue = 0;
        loan.AmountPastDue = 0m;
        loan.DateOfFirstDelinquency = null;
        var deferment = new LoanDeferment
        {
            LoanId = loan.LoanId, DefermentTypeCode = typeCode, StartDate = start, ExpectedEndDate = expectedEndDate, Status = DefermentStatuses.Open,
            IsRestrictedType = type!.RequiresSpecialPermission, IsGrantedWhilePastDue = pastDue, IsBackDated = backDated,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            PriorNextPaymentDueDate = prior.nextDue, PriorPartialPaymentAmount = prior.PartialPaymentAmount, PriorCurrentPaymentTermId = prior.CurrentPaymentTermId,
            PriorTermCounts = prior.Counts.Length <= 500 ? prior.Counts : null,
        };
        var lines = new List<string>();
        if (backDated) lines.Add($"Back-dated to {start:yyyy-MM-dd} on {today:yyyy-MM-dd}.");
        if (pastDue) lines.Add($"The loan was past due ({owedPastDue:C} before it was cleared) on {today:yyyy-MM-dd}.");

        var waived = 0m;
        if (waiveLateFees)
        {
            var fees = await db.LoanLateFees.Where(f => f.LoanId == loanId).ToListAsync(ct);
            waived = LateFeeWaiverService.WaiveAll(db, loan, fees, today, $"Deferment ({typeCode}) granted {today:yyyy-MM-dd}");
            deferment.LateFeesWaived = waived;
            lines.Add($"Late fees waived: {waived:C}.");
        }

        // Bills and ACH debits for the deferred due dates are cancelled (Q-135 d). A bill that also carries other loans can't be cancelled for one of them: it is left and reported.
        var cancelled = 0;
        var left = 0;
        var bills = await db.BillingStatements.Include(b => b.Loans)
            .Where(b => b.DueDate >= start && b.PrintStatus != BillPrintStatuses.Replaced && b.PrintStatus != BillPrintStatuses.Cancelled && b.Loans.Any(l => l.LoanId == loanId))
            .ToListAsync(ct);
        foreach (var bill in bills)
        {
            if (bill.Loans.Any(l => l.LoanId != loanId)) { left++; continue; }
            bill.PrintStatus = BillPrintStatuses.Cancelled;
            bill.HeldReason = $"Cancelled: the loan was deferred on {today:yyyy-MM-dd}.";
            foreach (var row in bill.Loans) row.DueDate = null; // so the loan can be billed for that due date again if it falls due later
            cancelled++;
        }
        if (cancelled > 0) lines.Add($"{cancelled} bill(s) cancelled.");
        if (lines.Count > 0)
        {
            var text = string.Join(' ', lines);
            deferment.Note = string.IsNullOrEmpty(deferment.Note) ? text : $"{deferment.Note}\n{text}";
            if (deferment.Note.Length > 2000) deferment.Note = deferment.Note[^2000..];
        }

        db.LoanDeferments.Add(deferment);
        LoanTimeline.RecordDefermentBegan(db, loan, deferment, start);
        using (allowances.Allow([.. LoanChanges, .. LateFeeWaiverService.WaiverChanges, .. BillChanges]))
            await EntityEditing.SaveAsync(db, ct);
        return new GrantResult(deferment.LoanDefermentId, waived, cancelled, left, pastDue, backDated);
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
        LoanTimeline.Add(db, deferment.Loan, business.Today, LoanEventTypes.DefermentMoved, $"Deferment end moved from {old:yyyy-MM-dd} to {newExpectedEnd:yyyy-MM-dd}; repayment starts {DefermentRules.RepaymentStarts(newExpectedEnd):yyyy-MM-dd}", reason!.Trim(), deferment: deferment);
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
        LoanTimeline.Add(db, loan, business.Today, LoanEventTypes.DefermentEnded, $"Deferment undone: the loan is back in repayment, next payment due {due:yyyy-MM-dd}", reason!.Trim(), deferment: deferment);
        using (allowances.Allow(LoanChanges))
            await EntityEditing.SaveAsync(db, ct);
    }
}
