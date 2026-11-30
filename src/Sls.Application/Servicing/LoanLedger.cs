using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>
/// One loan's money over time: brings interest forward a day at a time, applies payments, and
/// recalculates from a date when a payment is backdated or reversed (docs/02-data-model.md,
/// "Posting, backdating and reversing"). Shared by the nightly interest job and payment posting,
/// so both calculate interest exactly the same way. Works on tracked entities; the caller saves.
/// </summary>
internal sealed class LoanLedger
{
    /// <summary>
    /// Fields a payment, reversal or interest day changes. Staff can only view them (Q-59), so posting and
    /// reversing allow them for that save, after checking the user may post or reverse payments.
    /// </summary>
    public static readonly FieldKey[] ChangedFields =
    [
        .. new[]
        {
            nameof(Loan.PrincipalBalance), nameof(Loan.InterestAccrued), nameof(Loan.InterestPaid), nameof(Loan.LastAccrualDate),
            nameof(Loan.DateLastPaid), nameof(Loan.LateFeePaid), nameof(Loan.ReturnedFeePaid), nameof(Loan.SkipTraceFeePaid), nameof(Loan.NextPaymentDueDate), nameof(Loan.PartialPaymentAmount),
            nameof(Loan.LoanStatus), nameof(Loan.LoanStatusDate), nameof(Loan.LoanClosedDate),
            nameof(Loan.PaymentDueDay), nameof(Loan.CurrentPaymentTermId), // follow the due date along the schedule (Q-88)
        }.Select(f => new FieldKey(nameof(Loan), f)),
        .. new[]
        {
            nameof(Payment.InterestAmount), nameof(Payment.LateFeeAmount), nameof(Payment.ReturnedFeeAmount), nameof(Payment.SkipTraceFeeAmount), nameof(Payment.PrincipalAmount), nameof(Payment.MonthsAdvanced),
            nameof(Payment.DueDateBefore), nameof(Payment.DueDateAfter), nameof(Payment.PartialBefore), nameof(Payment.PartialAfter), nameof(Payment.ReversalReason), nameof(Payment.AchReturnCode),
        }.Select(f => new FieldKey(nameof(Payment), f)),
        .. new[]
        {
            FieldCatalog.CreateField, nameof(LoanDailyInterest.PrincipalBalance), nameof(LoanDailyInterest.AnnualRate),
            nameof(LoanDailyInterest.DaysInYear), nameof(LoanDailyInterest.InterestAmount),
        }.Select(f => new FieldKey(nameof(LoanDailyInterest), f)),
        new(nameof(LoanTransaction), FieldCatalog.CreateField), // the journal rows for the change (Q-83)
    ];

    private readonly SlsDbContext _db;
    private readonly LoanProgram _program;
    private readonly RepaymentSchedule _schedule;
    private readonly List<VariableRateEntry> _scheduleEntries;
    private readonly List<Payment> _payments;
    private readonly Dictionary<DateOnly, LoanDailyInterest> _days;
    private readonly Dictionary<DateOnly, decimal> _keptRates = [];
    private readonly DateOnly? _lastPaidBefore; // the latest payment before the recalculation window

    // What the loaded rows held before this ledger changed anything, for the journal (Q-83).
    private readonly Dictionary<int, (decimal Interest, decimal LateFee, decimal ReturnedFee, decimal SkipTraceFee, decimal Principal, bool Reversed)> _paymentsBefore;
    private readonly Dictionary<DateOnly, decimal> _daysBefore;
    private Payment? _added;
    private Payment? _reversed;
    private LoanEvent? _reopened; // the "no longer paid off" event of an undo, dropped again if the same ledger pays the loan off again

    public Loan Loan { get; }

    /// <summary>The returned payment and skip tracing fee balances now (Q-138): assessed − paid − waived.</summary>
    private decimal ReturnedFeeOwed => Loan.ReturnedFeeAssessed - Loan.ReturnedFeePaid - Loan.ReturnedFeeWaived;
    private decimal SkipTraceFeeOwed => Loan.SkipTraceFeeAssessed - Loan.SkipTraceFeePaid - Loan.SkipTraceFeeWaived;

    private LoanLedger(SlsDbContext db, Loan loan, LoanProgram program, List<PaymentTerm> terms,
        List<VariableRateEntry> scheduleEntries, List<Payment> payments, List<LoanDailyInterest> days, DateOnly? lastPaidBefore)
    {
        _db = db;
        _lastPaidBefore = lastPaidBefore;
        Loan = loan;
        _program = program;
        _schedule = RepaymentSchedule.Build(terms.Select(TermPlan.Step));
        _scheduleEntries = scheduleEntries;
        _payments = payments;
        _days = days.ToDictionary(d => d.InterestDate);
        _paymentsBefore = payments.ToDictionary(p => p.PaymentId, p => (p.InterestAmount, p.LateFeeAmount, p.ReturnedFeeAmount, p.SkipTraceFeeAmount, p.PrincipalAmount, p.IsReversed));
        _daysBefore = days.ToDictionary(d => d.InterestDate, d => d.InterestAmount);
    }

    /// <summary>Loads the loan (tracked) and, if <paramref name="from"/> is given, its payments and interest days from then on.</summary>
    public static async Task<LoanLedger?> LoadAsync(SlsDbContext db, int loanId, DateOnly? from, CancellationToken ct)
    {
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanId == loanId, ct);
        if (loan is null) return null;
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var terms = await db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId).ToListAsync(ct);
        var entries = loan.VariableRateScheduleId is { } scheduleId
            ? await db.VariableRateEntries.AsNoTracking().Where(e => e.VariableRateScheduleId == scheduleId).ToListAsync(ct)
            : [];
        var payments = from is { } f
            ? await db.Payments.Where(p => p.LoanId == loanId && p.EffectiveDate >= f).ToListAsync(ct)
            : [];
        var days = from is { } d
            ? await db.LoanDailyInterest.Where(x => x.LoanId == loanId && x.InterestDate >= d).ToListAsync(ct)
            : [];
        var lastPaidBefore = from is { } b
            ? await db.Payments.Where(p => p.LoanId == loanId && !p.IsReversed && !p.IsForgiveness && p.EffectiveDate < b).MaxAsync(p => (DateOnly?)p.EffectiveDate, ct)
            : null;
        return new LoanLedger(db, loan, program, terms, entries, payments, days, lastPaidBefore);
    }

    /// <summary>The first day not yet charged.</summary>
    public DateOnly NextInterestDay => Loan.LastAccrualDate?.AddDays(1) ?? Loan.InterestStartDate;

    /// <summary>The rate a day not charged before gets: the fixed rate, or the schedule's rate that day minus the ACH discount.</summary>
    private decimal RateFor(DateOnly day)
    {
        if (_keptRates.TryGetValue(day, out var kept)) return kept; // a recalculated day keeps its original rate
        if (Loan.RateType == RateTypes.Fixed) return Loan.CurrentInterestRate;
        var scheduleRate = VariableRateRules.RateOn(_scheduleEntries, day)
            ?? throw new ValidationException($"Loan {Loan.LoanNumber}'s rate schedule has no rate for {day:yyyy-MM-dd}.");
        return Math.Max(0m, scheduleRate - Loan.AchRateDiscountApplied);
    }

    /// <summary>Charges each day from <see cref="NextInterestDay"/> through <paramref name="through"/>. Returns the interest added.</summary>
    public decimal AccrueThrough(DateOnly through, int? accrualRunId)
    {
        var total = 0m;
        var first = NextInterestDay;
        for (var day = first; day <= through; day = day.AddDays(1))
        {
            var rate = RateFor(day);
            var amount = Loan.PrincipalBalance > 0 ? InterestMath.DailyInterest(Loan.PrincipalBalance, rate, day) : 0m;

            if (_days.TryGetValue(day, out var row))
            {
                row.PrincipalBalance = Loan.PrincipalBalance;
                row.AnnualRate = rate;
                row.InterestAmount = amount;
            }
            else if (amount > 0)
            {
                row = new LoanDailyInterest
                {
                    LoanId = Loan.LoanId, InterestDate = day, PrincipalBalance = Loan.PrincipalBalance, AnnualRate = rate,
                    DaysInYear = (short)InterestMath.DaysInYear(day), InterestAmount = amount, AccrualRunId = accrualRunId,
                };
                _db.LoanDailyInterest.Add(row);
                _days[day] = row;
            }
            Loan.InterestAccrued += amount;
            total += amount;
        }
        if (through >= first) Loan.LastAccrualDate = through;
        return total;
    }

    /// <summary>
    /// Posts a new payment, or reverses one, recalculating from its effective date: later payments and
    /// interest days are undone, then reapplied in date order on the corrected balance.
    /// </summary>
    public void Recalculate(DateOnly from, (Payment Payment, decimal Amount)? add, Payment? reverse, DateOnly today)
    {
        var interestThrough = Loan.LastAccrualDate;
        var redo = Undo(from, today);
        if (reverse is not null)
        {
            reverse.IsReversed = true;
            _reversed = reverse;
            redo.RemoveAll(r => ReferenceEquals(r.Payment, reverse));
        }
        if (add is { } a)
        {
            redo.Add(a);
            _db.Payments.Add(a.Payment);
            _added = a.Payment;
        }

        foreach (var (payment, amount) in redo.OrderBy(r => r.Payment.EffectiveDate).ThenBy(r => r.Payment.PaymentId == 0 ? int.MaxValue : r.Payment.PaymentId))
        {
            AccrueThrough(payment.EffectiveDate.AddDays(-1), null); // a payment pays interest through the day before (Q-61)
            try { Apply(payment, amount); }
            catch (PaymentTooLargeException ex) when (!ReferenceEquals(payment, add?.Payment))
            {
                // A later payment no longer fits once the earlier ones changed (Q-91: single-balance payments are never split).
                throw new ValidationException($"This would change the {amount:C} {ApplicationMethods.Describe(payment.ApplicationMethod).ToLowerInvariant()} "
                    + $"payment effective {payment.EffectiveDate:yyyy-MM-dd}, and it would no longer fit: {ex.Message} Reverse that payment first.");
            }
        }

        // Never leave interest charged through an earlier day than before; a new payment needs at least the day before it.
        var target = add is { } n && (interestThrough is null || n.Payment.EffectiveDate.AddDays(-1) > interestThrough)
            ? n.Payment.EffectiveDate.AddDays(-1)
            : interestThrough;
        if (target is { } t) AccrueThrough(t, null);

        // The due day and current term are those of the term the due date has reached (Q-88).
        if (Loan.NextPaymentDueDate is { } nextDue) // a deferred loan has no due date or term (R-76)
        {
            Loan.PaymentDueDay = (byte)nextDue.Day;
            if (_schedule.TermFor(nextDue) is { } termId) Loan.CurrentPaymentTermId = termId;
        }
    }

    /// <summary>
    /// Adds the journal rows (LoanTransaction, Q-83) for everything this ledger changed. They're worked out row
    /// by row, from each payment's split and each interest day's amount before and after, not from the loan's
    /// balances, so the cash/non-cash check notices if the two ever disagree. Call once, just before saving.
    /// </summary>
    public void WriteJournal(int? accrualRunId)
    {
        var trigger = _added ?? _reversed;

        // A day charged for the first time is accrued interest; a day charged before and charged again is a recalculation.
        var newDays = _days.Values.Where(d => !_daysBefore.ContainsKey(d.InterestDate)).ToList();
        var accrued = newDays.Sum(d => d.InterestAmount);
        if (accrued != 0)
            Add(TransactionTypes.Interest, 0, accrued, 0, 0, 0, newDays.Max(d => d.InterestDate), trigger, accrualRunId: accrualRunId);
        var redone = _days.Values.Where(d => _daysBefore.TryGetValue(d.InterestDate, out var before) && d.InterestAmount != before).ToList();
        var recalculated = redone.Sum(d => d.InterestAmount - _daysBefore[d.InterestDate]);
        if (recalculated != 0)
        {
            var from = redone.Min(d => d.InterestDate);
            Add(TransactionTypes.Recalc, 0, recalculated, 0, 0, 0, from, trigger, $"Interest from {from:yyyy-MM-dd} recalculated");
        }

        // A payment lowers what's owed by its split; a reversal puts back the split it had.
        if (_added is { } added)
            Add(added.IsForgiveness ? TransactionTypes.Forgive : TransactionTypes.Payment, -added.PrincipalAmount, -added.InterestAmount, -added.LateFeeAmount, -added.ReturnedFeeAmount, -added.SkipTraceFeeAmount, added.EffectiveDate, added);
        foreach (var p in _payments)
        {
            var before = _paymentsBefore[p.PaymentId];
            if (ReferenceEquals(p, _reversed))
                Add(p.IsForgiveness ? TransactionTypes.ForgiveReversal : TransactionTypes.Reversal, before.Principal, before.Interest, before.LateFee, before.ReturnedFee, before.SkipTraceFee, p.EffectiveDate, p);
            else if (!p.IsReversed && (p.PrincipalAmount, p.InterestAmount, p.LateFeeAmount, p.ReturnedFeeAmount, p.SkipTraceFeeAmount) != (before.Principal, before.Interest, before.LateFee, before.ReturnedFee, before.SkipTraceFee))
                Add(TransactionTypes.Recalc, before.Principal - p.PrincipalAmount, before.Interest - p.InterestAmount, before.LateFee - p.LateFeeAmount, before.ReturnedFee - p.ReturnedFeeAmount, before.SkipTraceFee - p.SkipTraceFeeAmount,
                    p.EffectiveDate, p, $"Split of the payment effective {p.EffectiveDate:yyyy-MM-dd} recalculated");
        }
    }

    private void Add(string type, decimal principal, decimal interest, decimal lateFee, decimal returnedFee, decimal skipTraceFee, DateOnly effective, Payment? payment,
        string? note = null, int? accrualRunId = null) =>
        _db.LoanTransactions.Add(new LoanTransaction
        {
            LoanId = Loan.LoanId, TransactionType = type, PrincipalChange = principal, InterestChange = interest, LateFeeChange = lateFee, ReturnedFeeChange = returnedFee, SkipTraceFeeChange = skipTraceFee,
            EffectiveDate = effective, Payment = payment, AccrualRunId = accrualRunId, Note = note,
        });

    /// <summary>The payoff on <paramref name="day"/>: interest through the day before, late fees and principal. Changes nothing saved.</summary>
    public decimal PayoffOn(DateOnly day)
    {
        Undo(day, day);
        AccrueThrough(day.AddDays(-1), null);
        return PaymentSplit.Payoff(Loan.InterestAccrued, Loan.LateFeeAssessed - Loan.LateFeePaid - Loan.LateFeeWaived, Loan.PrincipalBalance, ReturnedFeeOwed, SkipTraceFeeOwed);
    }

    /// <summary>
    /// The most a payment effective on <paramref name="day"/> can be (Q-63, Q-91): the payoff, or for a single-balance
    /// method, that balance. Changes the tracked loan without saving, so use a context that isn't saved afterwards.
    /// </summary>
    public decimal LimitOn(DateOnly day, string method)
    {
        var payoff = PayoffOn(day);
        return method switch
        {
            ApplicationMethods.PrincipalOnly => Loan.PrincipalBalance,
            ApplicationMethods.InterestOnly => Math.Max(0m, InterestMath.ToCents(Loan.InterestAccrued)),
            ApplicationMethods.LateFeeOnly => Math.Max(0m, Loan.LateFeeAssessed - Loan.LateFeePaid - Loan.LateFeeWaived),
            _ => payoff,
        };
    }

    /// <summary>The annual rate charged on <paramref name="day"/>: the fixed rate, or the schedule's rate less any ACH discount.</summary>
    public decimal RateOn(DateOnly day) => RateFor(day);

    /// <summary>One day's interest on today's principal at <paramref name="day"/>'s rate (Q-101's "daily interest"), to the cent.</summary>
    public decimal DailyInterestOn(DateOnly day) =>
        Loan.PrincipalBalance > 0 ? InterestMath.DailyInterest(Loan.PrincipalBalance, RateFor(day), day) : 0m;

    /// <summary>The scheduled payment for the loan's next due date: what the due date rules count against (Q-88).</summary>
    public decimal ScheduledPayment => Loan.NextPaymentDueDate is { } next ? _schedule.AmountDue(next) : 0m;

    /// <summary>Takes back the payments and interest days from <paramref name="from"/> on, newest first. Returns the payments to reapply.</summary>
    private List<(Payment Payment, decimal Amount)> Undo(DateOnly from, DateOnly today)
    {
        var undone = new List<(Payment, decimal)>();
        foreach (var p in _payments.Where(p => !p.IsReversed && p.EffectiveDate >= from)
                     .OrderByDescending(p => p.EffectiveDate).ThenByDescending(p => p.PaymentId))
        {
            Loan.PrincipalBalance += p.PrincipalAmount;
            Loan.InterestAccrued += p.InterestAmount;
            Loan.InterestPaid -= p.InterestAmount;
            Loan.LateFeePaid -= p.LateFeeAmount;
            Loan.ReturnedFeePaid -= p.ReturnedFeeAmount;
            Loan.SkipTraceFeePaid -= p.SkipTraceFeeAmount;
            Loan.NextPaymentDueDate = p.DueDateBefore;
            Loan.PartialPaymentAmount = p.PartialBefore;
            undone.Add((p, p.InterestAmount + p.LateFeeAmount + p.ReturnedFeeAmount + p.SkipTraceFeeAmount + p.PrincipalAmount));
        }

        foreach (var day in _days.Values.Where(d => d.InterestDate >= from))
        {
            _keptRates[day.InterestDate] = day.AnnualRate;
            Loan.InterestAccrued -= day.InterestAmount;
            day.InterestAmount = 0; // recharged by AccrueThrough
        }
        if (Loan.LastAccrualDate >= from)
            Loan.LastAccrualDate = from.AddDays(-1) < Loan.InterestStartDate ? null : from.AddDays(-1);

        if (undone.Count > 0)
        {
            Loan.DateLastPaid = _lastPaidBefore;
            if (Loan.LoanStatus == LoanStatuses.PaidOff)
            {
                Loan.LoanStatus = Loan.NextPaymentDueDate is null ? LoanStatuses.Deferred : LoanStatuses.Active; // set again when reapplied if it's still paid in full (Q-64); a loan with no due date was deferred
                Loan.LoanStatusDate = today;
                Loan.LoanClosedDate = null;
                _reopened = LoanTimeline.Add(_db, Loan, today, LoanEventTypes.StatusChanged, $"Status changed from {LoanStatuses.PaidOff} to {Loan.LoanStatus}: a payment was reversed");
            }
        }
        return undone;
    }

    private void Apply(Payment p, decimal amount)
    {
        var split = PaymentSplit.Apply(amount, Loan.InterestAccrued, Loan.LateFeeAssessed - Loan.LateFeePaid - Loan.LateFeeWaived, Loan.PrincipalBalance, p.ApplicationMethod, ReturnedFeeOwed, SkipTraceFeeOwed);
        // Only payments whose code says so move the due date (Q-91).
        var current = Loan.NextPaymentDueDate; // empty on a deferred loan: a payment there never moves a due date (Q-132 a)
        var due = p.AdvancesDueDate && current is { } now
            ? DueDateRules.Advance(now, Loan.PartialPaymentAmount, amount, _schedule, _program.OnTimePaymentPercent)
            : new DueDateRules.Result(current ?? default, Loan.PartialPaymentAmount, 0);

        p.InterestAmount = split.Interest;
        p.LateFeeAmount = split.LateFee;
        p.ReturnedFeeAmount = split.ReturnedFee;
        p.SkipTraceFeeAmount = split.SkipTraceFee;
        p.PrincipalAmount = split.Principal;
        p.DueDateBefore = Loan.NextPaymentDueDate;
        p.PartialBefore = Loan.PartialPaymentAmount;
        p.DueDateAfter = current is null ? null : due.NextDueDate;
        p.PartialAfter = due.PartialAfter;
        p.MonthsAdvanced = due.MonthsAdvanced;

        Loan.InterestAccrued -= split.Interest;
        Loan.InterestPaid += split.Interest;
        Loan.LateFeePaid += split.LateFee;
        Loan.ReturnedFeePaid += split.ReturnedFee;
        Loan.SkipTraceFeePaid += split.SkipTraceFee;
        Loan.PrincipalBalance -= split.Principal;
        Loan.NextPaymentDueDate = current is null ? null : due.NextDueDate;
        Loan.PartialPaymentAmount = due.PartialAfter;
        if (!p.IsForgiveness) // a forgiveness isn't a payment by the borrower
            Loan.DateLastPaid = Loan.DateLastPaid is { } last && last > p.EffectiveDate ? last : p.EffectiveDate;

        if (Loan.PrincipalBalance == 0 && InterestMath.ToCents(Loan.InterestAccrued) <= 0 && Loan.LateFeeAssessed - Loan.LateFeePaid - Loan.LateFeeWaived <= 0 && ReturnedFeeOwed <= 0 && SkipTraceFeeOwed <= 0)
        {
            // Timeline (Q-136): paid off now, unless it was paid off before this change and only reopened while payments were re-applied.
            if (_reopened is not null) { _db.Entry(_reopened).State = EntityState.Detached; _reopened = null; }
            else if (Loan.LoanStatus != LoanStatuses.PaidOff)
                LoanTimeline.Add(_db, Loan, p.EffectiveDate, LoanEventTypes.StatusChanged, $"Status changed from {Loan.LoanStatus} to {LoanStatuses.PaidOff}: the loan was paid in full");
            Loan.LoanStatus = LoanStatuses.PaidOff; // Q-64
            Loan.LoanStatusDate = p.EffectiveDate;
            Loan.LoanClosedDate = p.EffectiveDate;
        }
    }
}
