using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>The Payments page: posting and reversing payments (docs/02-data-model.md, "Posting, backdating and reversing").</summary>
public class PaymentService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    public const int DailyInterestShown = 120;

    public async Task<List<Payment>> ListAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Payments.AsNoTracking().Include(p => p.GroupPayment).Where(p => p.LoanId == loanId)
            .OrderByDescending(p => p.EffectiveDate).ThenByDescending(p => p.PaymentId).ToListAsync(ct);
    }

    /// <summary>The latest days of interest, newest first: how the loan's interest was worked out.</summary>
    public async Task<List<LoanDailyInterest>> DailyInterestAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanDailyInterest.AsNoTracking().Where(d => d.LoanId == loanId)
            .OrderByDescending(d => d.InterestDate).Take(DailyInterestShown).ToListAsync(ct);
    }

    /// <summary>What a payment effective on <paramref name="day"/> would need to pay the loan off.</summary>
    public async Task<decimal> PayoffAsync(int loanId, DateOnly day, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ledger = await LoanLedger.LoadAsync(db, loanId, day, ct) ?? throw new ValidationException("This loan isn't on file.");
        return ledger.PayoffOn(day); // nothing is saved
    }

    /// <summary>The active payment application codes (Q-91), for choosing one when posting.</summary>
    public async Task<List<PaymentApplicationCode>> ActiveCodesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PaymentApplicationCodes.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.ApplicationCode).ToListAsync(ct);
    }

    /// <param name="applicationCode">A payment application code (Q-91), or null for the standard order, moving the due date.</param>
    /// <param name="forgivenessNote">Why, for a forgiveness posted by hand (R-117): required when the loan's program method is Service obligation.</param>
    public Task<int> PostAsync(int loanId, byte[] loanRowVersion, decimal amount, DateOnly effectiveDate, string source, string? applicationCode = null, string? forgivenessNote = null, CancellationToken ct = default) =>
        PostAsync(loanId, loanRowVersion, amount, effectiveDate, source, applicationCode, alsoSave: null, ct, forgivenessNote);

    /// <param name="alsoSave">Called with the payment and the context just before the save, so something else (a forgiveness batch row pointing at the payment) is saved in the same transaction.</param>
    public async Task<int> PostAsync(int loanId, byte[] loanRowVersion, decimal amount, DateOnly effectiveDate, string source,
        string? applicationCode, Action<SlsDbContext, Payment>? alsoSave, CancellationToken ct = default, string? forgivenessNote = null)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(Payment))) throw new FieldPermissionException(["add Payment records"]);

        var today = business.Today;
        var problems = new List<string>();
        if (amount <= 0) problems.Add("Enter the payment amount.");
        else if (decimal.Round(amount, 2) != amount) problems.Add("The amount can have at most 2 decimal places.");
        if (effectiveDate > today) problems.Add("The effective date can't be in the future.");
        if (!PaymentSources.All.Contains(source)) problems.Add("Choose where the payment came from.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ledger = await LoanLedger.LoadAsync(db, loanId, effectiveDate, ct) ?? throw new ValidationException("This loan isn't on file.");
        var loan = ledger.Loan;
        if (loan.LoanStatus is not (LoanStatuses.Active or LoanStatuses.Deferred))
            throw new ValidationException($"This loan is {loan.LoanStatus}. Only active or deferred loans take payments; reverse the payoff payment first if it was paid off by mistake.");
        if (effectiveDate < loan.LoanOpenDate) throw new ValidationException("The effective date can't be before the loan opened.");
        db.Entry(loan).Property(l => l.RowVersion).OriginalValue = loanRowVersion;

        var payment = new Payment { LoanId = loanId, EffectiveDate = effectiveDate, ProcessedDate = today, PaymentSource = source };
        if (!string.IsNullOrWhiteSpace(applicationCode))
        {
            var code = await db.PaymentApplicationCodes.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationCode == applicationCode.Trim() && c.IsActive, ct)
                ?? throw new ValidationException("Choose an active payment code.");
            (payment.ApplicationCode, payment.ApplicationMethod, payment.AdvancesDueDate, payment.IsForgiveness) = (code.ApplicationCode, code.ApplicationMethod, code.AdvancesDueDate, code.IsForgiveness);
        }
        // A forgiveness posted by hand follows the program's method (R-117). A batch (alsoSave given) was already checked by its own plan.
        if (payment.IsForgiveness && alsoSave is null)
        {
            var method = await db.LoanPrograms.AsNoTracking().Where(p => p.LoanTypeCode == loan.LoanTypeCode).Select(p => p.ForgivenessMethod).SingleOrDefaultAsync(ct) ?? ForgivenessMethods.None;
            switch (method)
            {
                case ForgivenessMethods.Fixed or ForgivenessMethods.Percent when amount > ledger.PayoffOn(effectiveDate):
                    throw new ValidationException($"A forgiveness can't be more than the balance owed ({ledger.PayoffOn(effectiveDate):C}).");
                case ForgivenessMethods.Percent when amount > loan.OriginalPrincipalAmount:
                    throw new ValidationException($"A percentage forgiveness is a share of the original amount, so it can't be more than {loan.OriginalPrincipalAmount:C}.");
                case ForgivenessMethods.Service when string.IsNullOrWhiteSpace(forgivenessNote):
                    throw new ValidationException("Say why this service obligation is being forgiven (what the staff member saw, for example the verification received).");
                case ForgivenessMethods.Fixed or ForgivenessMethods.Percent or ForgivenessMethods.Service:
                    break;
                default:
                    throw new ValidationException("This loan's program doesn't forgive loans (its forgiveness method is No forgiveness). Change the method on Loan Programs first.");
            }
        }
        try { ledger.Recalculate(effectiveDate, (payment, amount), reverse: null, today); }
        catch (PaymentTooLargeException ex) when (ex.Balance is null) { throw new ValidationException(ex.Message + " Payments can't be more than the payoff (Q-63)."); }
        catch (PaymentTooLargeException ex) { throw new ValidationException(ex.Message + $" Payment code {payment.ApplicationCode} puts it all on {ex.Balance}, so it can't be more than that (Q-91)."); }
        ledger.WriteJournal(accrualRunId: null);
        if (payment.IsForgiveness) // R-108: the loan's timeline says it was forgiven
            LoanTimeline.Add(db, loan, effectiveDate, LoanEventTypes.Forgiven, $"Forgiven: {LoanTimeline.Money(amount)}", $"Posted with payment code {payment.ApplicationCode}" + (string.IsNullOrWhiteSpace(forgivenessNote) ? "" : $". Reason: {forgivenessNote.Trim()}"));
        alsoSave?.Invoke(db, payment);

        await SaveAsync(db, ct);
        return payment.PaymentId;
    }

    /// <summary>The returned payment fee a program would charge on a loan, 0 when it is switched off (Q-137): what the Payments page offers beside the reason Returned.</summary>
    public async Task<decimal> ReturnedFeeOfferAsync(int loanId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var program = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId).Select(l => l.Program).SingleOrDefaultAsync(ct);
        return program is null ? 0m : LoanFeeService.AmountFor(LoanFeeTypes.Returned, program);
    }

    /// <param name="reason">Why (Q-137), one of <see cref="ReversalReasons"/>; Other when not given.</param>
    /// <param name="chargeReturnedFee">Only with the reason Returned: also charge the program's returned payment fee, in the same save. Needs Loan Fee › Add new records.</param>
    /// <param name="achReturnCode">The bank's Nacha return code (R01, …) when an ACH debit was returned (R-112).</param>
    public Task ReverseAsync(int paymentId, byte[] paymentRowVersion, string? reason = null, bool chargeReturnedFee = false, string? achReturnCode = null, CancellationToken ct = default) =>
        ReverseCoreAsync(paymentId, paymentRowVersion, reason, chargeReturnedFee, achReturnCode, alsoSave: null, ct);

    /// <summary>
    /// Reverses a forgiveness payment from its batch (R-124): needs only Forgiveness Batch › Reversed At Utc = U, not the right to reverse payments. <paramref name="alsoSave"/> is called just
    /// before the save so the batch's row is marked reversed in the same transaction. The payment's reason is Posted by mistake or Other, and <paramref name="note"/> says why in words.
    /// </summary>
    public Task ReverseForgivenessAsync(int paymentId, byte[] paymentRowVersion, bool byMistake, string note, Action<SlsDbContext, Payment> alsoSave, CancellationToken ct = default) =>
        ReverseCoreAsync(paymentId, paymentRowVersion, byMistake ? ReversalReasons.Error : ReversalReasons.Other, false, null, alsoSave, ct, note);

    private async Task ReverseCoreAsync(int paymentId, byte[] paymentRowVersion, string? reason, bool chargeReturnedFee, string? achReturnCode, Action<SlsDbContext, Payment>? alsoSave,
        CancellationToken ct, string? forgivenessNote = null)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var found = await db.Payments.AsNoTracking().Where(p => p.PaymentId == paymentId).Select(p => new { p.LoanId, p.EffectiveDate, p.IsReversed, p.GroupPaymentId, p.IsForgiveness })
            .SingleOrDefaultAsync(ct) ?? throw new ValidationException("This payment isn't on file.");
        var fromBatch = alsoSave is not null;
        if (found.IsForgiveness)
        {
            // R-124: reversing a forgiveness has a permission of its own. From a batch that is all that's needed; a forgiveness posted by hand also needs the right to reverse payments.
            if (!set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedAtUtc))) throw new FieldPermissionException(["reverse a forgiveness (Forgiveness Batch › Reversed At Utc)"]);
            if (!fromBatch && !set.CanUpdate(nameof(Payment), nameof(Payment.IsReversed))) throw new FieldPermissionException(["update Payment › Is Reversed"]);
            if (!fromBatch && await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.PaymentId == paymentId).Select(l => (int?)l.ForgivenessBatchId).FirstOrDefaultAsync(ct) is { } batchId)
                throw new ValidationException($"This payment is a forgiveness from batch {batchId}. Reverse it on the Forgiveness Batches page, so the batch shows it.");
            if (chargeReturnedFee || reason == ReversalReasons.Returned) throw new ValidationException("A forgiveness can't be reversed as Returned: no money was paid.");
        }
        else if (!set.CanUpdate(nameof(Payment), nameof(Payment.IsReversed))) throw new FieldPermissionException(["update Payment › Is Reversed"]);
        if (found.IsReversed) throw new ValidationException("This payment has already been reversed.");
        if (found.GroupPaymentId is { } group)
            throw new ValidationException($"This payment is one loan's piece of group payment {group}. It's reversed with the whole group payment (Q-96).");

        var ledger = (await LoanLedger.LoadAsync(db, found.LoanId, found.EffectiveDate, ct))!;
        var payment = await db.Payments.SingleAsync(p => p.PaymentId == paymentId, ct); // the same tracked row the ledger loaded
        db.Entry(payment).Property(p => p.RowVersion).OriginalValue = paymentRowVersion;
        var why = string.IsNullOrWhiteSpace(reason) ? ReversalReasons.Other : reason.Trim();
        if (!ReversalReasons.All.Contains(why)) throw new ValidationException("Choose why the payment is being reversed.");
        if (chargeReturnedFee && why != ReversalReasons.Returned) throw new ValidationException("The returned payment fee can only be charged when the reason is Returned.");
        decimal fee = 0m;
        if (chargeReturnedFee)
        {
            if (!set.CanCreate(nameof(LoanFee))) throw new FieldPermissionException(["charge a returned payment fee (Loan Fee › Add new records)"]);
            var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == ledger.Loan.LoanTypeCode, ct);
            fee = LoanFeeService.AmountFor(LoanFeeTypes.Returned, program);
            if (fee <= 0m) throw new ValidationException("This loan's program doesn't charge a returned payment fee.");
        }

        var today = business.Today;
        payment.ReversalReason = why;
        payment.AchReturnCode = achReturnCode;
        ledger.Recalculate(found.EffectiveDate, add: null, reverse: payment, today);
        ledger.WriteJournal(accrualRunId: null);
        if (chargeReturnedFee)
            LoanFeeService.Add(db, ledger.Loan, LoanFeeTypes.Returned, fee, today,
                $"Payment of {payment.TotalAmount:C} effective {payment.EffectiveDate:yyyy-MM-dd} was returned", payment.PaymentId);
        if (found.IsForgiveness)
            LoanTimeline.Add(db, ledger.Loan, today, LoanEventTypes.Forgiven, $"Forgiveness reversed: {LoanTimeline.Money(payment.TotalAmount)} effective {payment.EffectiveDate:yyyy-MM-dd}",
                string.IsNullOrWhiteSpace(forgivenessNote) ? ReversalReasons.Label(why) : forgivenessNote.Trim());
        alsoSave?.Invoke(db, payment);
        // A forgiveness reversed from its batch is allowed by Forgiveness Batch › Reversed At Utc alone, so the reversal flag is allowed for this save.
        using (allowances.Allow(found.IsForgiveness && fromBatch ? [.. LoanFeeService.FeeChanges, new FieldKey(nameof(Payment), nameof(Payment.IsReversed))] : LoanFeeService.FeeChanges))
            await SaveAsync(db, ct);
    }

    /// <summary>The user may post or reverse (checked above); the balances, later payments and interest days follow from it.</summary>
    private async Task SaveAsync(SlsDbContext db, CancellationToken ct)
    {
        using (allowances.Allow(LoanLedger.ChangedFields))
            await EntityEditing.SaveAsync(db, ct);
    }
}

public sealed record AccrualSummary(int? AccrualRunId, DateOnly AsOfDate, int LoanCount, int FailedCount, decimal TotalInterest,
    IReadOnlyList<(string LoanNumber, decimal Interest)> Loans, IReadOnlyList<(string LoanNumber, string Problem)> Failures);

/// <summary>
/// The nightly interest job (Sls.Jobs.Accrual): charges every active loan's interest up to the as-of date.
/// Safe to rerun (a charged day is never charged again) and catches up after a missed night. Each loan is
/// saved on its own, so one failing loan doesn't stop the rest. Runs as SYSTEM.
/// </summary>
public class AccrualService(IDbContextFactory<SlsDbContext> dbFactory, TimeProvider clock)
{
    public async Task<AccrualSummary> RunAsync(DateOnly asOf, bool dryRun, CancellationToken ct = default)
    {
        List<int> loanIds;
        AccrualRun? run = null;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            loanIds = await db.Loans.AsNoTracking()
                .Where(l => (l.LoanStatus == LoanStatuses.Active || l.LoanStatus == LoanStatuses.Deferred) && l.InterestStartDate <= asOf && (l.LastAccrualDate == null || l.LastAccrualDate < asOf))
                .OrderBy(l => l.LoanId).Select(l => l.LoanId).ToListAsync(ct);
            if (!dryRun)
            {
                run = new AccrualRun { AsOfDate = asOf, StartedAtUtc = clock.GetUtcNow().UtcDateTime };
                db.AccrualRuns.Add(run);
                await db.SaveChangesAsync(ct);
            }
        }

        var loans = new List<(string, decimal)>();
        var failures = new List<(string, string)>();
        foreach (var loanId in loanIds)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            string loanNumber = loanId.ToString();
            try
            {
                var ledger = (await LoanLedger.LoadAsync(db, loanId, from: null, ct))!;
                loanNumber = ledger.Loan.LoanNumber;
                var interest = ledger.AccrueThrough(asOf, run?.AccrualRunId);
                ledger.WriteJournal(run?.AccrualRunId);
                if (!dryRun) await db.SaveChangesAsync(ct);
                loans.Add((loanNumber, interest));
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException)
            {
                // e.g. a rate schedule gap, or a payment posted at the same moment; the next run catches it up
                failures.Add((loanNumber, ex is ValidationException ? ex.Message : "changed by someone else during the run"));
            }
        }

        var total = loans.Sum(l => l.Item2);
        if (run is not null)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.AccrualRuns.Attach(run);
            run.LoanCount = loans.Count;
            run.FailedCount = failures.Count;
            run.TotalInterest = total;
            run.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
        return new AccrualSummary(run?.AccrualRunId, asOf, loans.Count, failures.Count, total, loans, failures);
    }
}
