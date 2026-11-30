using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public sealed record BalanceTotals(decimal Principal, decimal Interest, decimal LateFee, decimal ReturnedFee = 0m, decimal SkipTraceFee = 0m)
{
    public static readonly BalanceTotals Zero = new(0, 0, 0);
    public static BalanceTotals operator +(BalanceTotals a, BalanceTotals b) => new(a.Principal + b.Principal, a.Interest + b.Interest, a.LateFee + b.LateFee, a.ReturnedFee + b.ReturnedFee, a.SkipTraceFee + b.SkipTraceFee);
}

/// <param name="Source">For cash lines, the payment source (ACH, check, other).</param>
public sealed record ActivityLine(string TransactionType, string? Source, int Count, BalanceTotals Amounts)
{
    public bool IsCash => TransactionTypes.IsCash(TransactionType);
}

public sealed record AdviceLine(CashNonCashAdvice Advice, string LoanNumber, string? BorrowerAccountNumber, string? ReviewedBy);

public sealed record TransactionLine(
    long LoanTransactionId, int LoanId, string LoanNumber, string TransactionType, string? Source, DateOnly EffectiveDate, DateTime PostedAtUtc,
    BalanceTotals Amounts, string? Note)
{
    public bool IsCash => TransactionTypes.IsCash(TransactionType);
}

/// <summary>Which loans the loan detail lists (docs/09-reports.md, "Loan detail").</summary>
public enum LoanDetailView { CashActivity, Advices, AllChanged }

/// <summary>One loan's day: opening balances + its transactions = closing balances, unless it has an advice.</summary>
public sealed record LoanDetailLine(
    int LoanId, string LoanNumber, string? BorrowerAccountNumber, BalanceTotals Opening, IReadOnlyList<TransactionLine> Transactions,
    BalanceTotals Closing, bool HasAdvice)
{
    public bool HasCash => Transactions.Any(t => t.IsCash);
    public BalanceTotals Cash => Sum(Transactions.Where(t => t.IsCash));
    public BalanceTotals NonCash => Sum(Transactions.Where(t => !t.IsCash));

    public bool IsIn(LoanDetailView view) => view switch
    {
        LoanDetailView.CashActivity => HasCash,
        LoanDetailView.Advices => HasAdvice,
        _ => true,
    };

    private static BalanceTotals Sum(IEnumerable<TransactionLine> lines) => lines.Aggregate(BalanceTotals.Zero, (s, t) => s + t.Amounts);
}

public sealed record CashNonCashReport(
    CashNonCashRun Run, string LenderCode, string LenderName, BalanceTotals Opening, IReadOnlyList<ActivityLine> Activity,
    BalanceTotals Closing, IReadOnlyList<AdviceLine> Advices)
{
    public BalanceTotals ActivityTotal => Activity.Aggregate(BalanceTotals.Zero, (sum, line) => sum + line.Amounts);

    /// <summary>Opening + activity = closing for the lender as a whole. False whenever there are advices.</summary>
    public bool AddsUp => Run.IsBaseline || Opening + ActivityTotal == Closing;

    /// <summary>
    /// Interest moved to whole cents on this day (Q-29, migration InterestInCents). Days checked before it had their interest
    /// figures rounded one by one afterwards, so they can be a few cents apart without anything being wrong.
    /// </summary>
    public static readonly DateOnly InterestInCentsFrom = new(2026, 11, 9);

    /// <summary>Why the totals don't add up: advices, or (only on days before the change to cents) rounding.</summary>
    public string? NotAddingUpReason => AddsUp ? null
        : Advices.Count > 0 ? "Opening balances plus the day's activity don't equal the closing balances. The advices below explain the difference."
        : Run.BusinessDate < InterestInCentsFrom
            ? "Opening balances plus the day's activity don't equal the closing balances by a few cents, and no loan has an advice. This day was "
              + $"checked before interest changed to whole cents on {InterestInCentsFrom:yyyy-MM-dd}: its interest figures were rounded one by one "
              + "afterwards, so they no longer add up exactly. Days checked since then aren't affected."
            : "Opening balances plus the day's activity don't equal the closing balances, but no loan has an advice. This shouldn't happen: report it.";
}

public sealed record LenderChoice(int LenderId, string LenderCode, string LenderName);

/// <summary>
/// The Reports › Cash / Non-Cash page (R-33, docs/09-reports.md): one lender's summary and advices for one
/// business day, the CSV downloads, and marking advices reviewed.
/// </summary>
public class CashNonCashReportService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser,
    TimeProvider clock)
{
    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanViewPage(FieldCatalog.CashNonCashPage);

    public async Task<bool> CanReviewAsync(CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        return set.CanUpdate(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.Status))
            && set.CanUpdate(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.ReviewNote));
    }

    public async Task<List<CashNonCashRun>> RunsAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.CashNonCashRuns.AsNoTracking().OrderByDescending(r => r.BusinessDate).Take(400).ToListAsync(ct);
    }

    public async Task<List<LenderChoice>> LendersAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode).Select(l => new LenderChoice(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    /// <summary>How many advices are still open, for the Home page warning. 0 if the user can't see the report.</summary>
    public async Task<int> OpenAdviceCountAsync(CancellationToken ct = default)
    {
        if (!await CanViewAsync(ct)) return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.CashNonCashAdvices.CountAsync(a => a.Status == AdviceStatuses.Open, ct);
    }

    public async Task<CashNonCashReport?> GetAsync(int runId, int lenderId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.CashNonCashRuns.AsNoTracking().SingleOrDefaultAsync(r => r.CashNonCashRunId == runId, ct);
        var lender = await db.Lenders.AsNoTracking().SingleOrDefaultAsync(l => l.LenderId == lenderId, ct);
        if (run is null || lender is null) return null;

        var closing = await TotalsAsync(db.LoanBalanceSnapshots.Where(s => s.BusinessDate == run.BusinessDate && s.LenderId == lenderId), ct);
        var opening = run.PreviousBusinessDate is { } previous
            ? await TotalsAsync(db.LoanBalanceSnapshots.Where(s => s.BusinessDate == previous && s.LenderId == lenderId), ct)
            : BalanceTotals.Zero;

        var activity = run.IsBaseline
            ? []
            : (await Window(db, run, lenderId)
                    .GroupBy(t => new { t.TransactionType, Source = t.Payment == null ? null : t.Payment.PaymentSource })
                    .Select(g => new { g.Key.TransactionType, g.Key.Source, Count = g.Count(),
                        Principal = g.Sum(t => t.PrincipalChange), Interest = g.Sum(t => t.InterestChange), LateFee = g.Sum(t => t.LateFeeChange),
                        Returned = g.Sum(t => t.ReturnedFeeChange), SkipTrace = g.Sum(t => t.SkipTraceFeeChange) })
                    .ToListAsync(ct))
                .Select(a => new ActivityLine(a.TransactionType, TransactionTypes.IsCash(a.TransactionType) ? a.Source : null, a.Count,
                    new BalanceTotals(a.Principal, a.Interest, a.LateFee, a.Returned, a.SkipTrace)))
                // Non-cash lines carry no source: merge, e.g., interest caught up by payments of different kinds.
                .GroupBy(a => (a.TransactionType, a.Source))
                .Select(g => new ActivityLine(g.Key.TransactionType, g.Key.Source, g.Sum(a => a.Count), g.Aggregate(BalanceTotals.Zero, (s, a) => s + a.Amounts)))
                .OrderBy(a => a.IsCash ? 0 : 1).ThenBy(a => Array.IndexOf(TransactionTypes.All, a.TransactionType)).ThenBy(a => a.Source)
                .ToList();

        var advices = await (
                from a in db.CashNonCashAdvices.AsNoTracking()
                where a.CashNonCashRunId == runId && a.LenderId == lenderId
                join l in db.Loans on a.LoanId equals l.LoanId
                join u in db.AppUsers on a.ReviewedByUserId equals u.UserId into reviewers
                from u in reviewers.DefaultIfEmpty()
                orderby l.LoanNumber, a.Balance
                select new AdviceLine(a, l.LoanNumber,
                    l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.AccountNumber).FirstOrDefault(),
                    u == null ? null : u.DisplayName))
            .ToListAsync(ct);

        return new CashNonCashReport(run, lender.LenderCode, lender.LenderName, opening, activity, closing, advices);
    }

    /// <summary>Every journal row in the report: the CSV download.</summary>
    public async Task<List<TransactionLine>> TransactionsAsync(int runId, int lenderId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.CashNonCashRuns.AsNoTracking().SingleAsync(r => r.CashNonCashRunId == runId, ct);
        if (run.IsBaseline) return [];
        return await Window(db, run, lenderId).OrderBy(t => t.LoanTransactionId)
            .Select(t => new TransactionLine(t.LoanTransactionId, t.LoanId, t.Loan.LoanNumber, t.TransactionType,
                t.Payment == null ? null : t.Payment.PaymentSource, t.EffectiveDate, t.CreatedAtUtc,
                new BalanceTotals(t.PrincipalChange, t.InterestChange, t.LateFeeChange, t.ReturnedFeeChange, t.SkipTraceFeeChange), t.Note))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Every loan of the lender that changed in the run: it has a transaction, its balances differ from the previous
    /// snapshot, or it has an advice. In loan number order. Empty for the baseline run.
    /// </summary>
    public async Task<List<LoanDetailLine>> LoanDetailAsync(int runId, int lenderId, CancellationToken ct = default)
    {
        var transactions = await TransactionsAsync(runId, lenderId, ct); // checks the permission
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.CashNonCashRuns.AsNoTracking().SingleAsync(r => r.CashNonCashRunId == runId, ct);
        if (run.IsBaseline) return [];

        // A loan's lender never changes, so the lender's snapshots on both days hold all its loans.
        var closing = await (
                from s in db.LoanBalanceSnapshots.AsNoTracking()
                where s.BusinessDate == run.BusinessDate && s.LenderId == lenderId
                join l in db.Loans on s.LoanId equals l.LoanId
                select new
                {
                    s.LoanId, l.LoanNumber, s.PrincipalBalance, s.InterestBalance, s.LateFeeBalance, s.ReturnedFeeBalance, s.SkipTraceFeeBalance,
                    Account = l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => p.Person.AccountNumber).FirstOrDefault(),
                })
            .ToListAsync(ct);
        var opening = await db.LoanBalanceSnapshots.AsNoTracking()
            .Where(s => s.BusinessDate == run.PreviousBusinessDate && s.LenderId == lenderId)
            .ToDictionaryAsync(s => s.LoanId, s => new BalanceTotals(s.PrincipalBalance, s.InterestBalance, s.LateFeeBalance, s.ReturnedFeeBalance, s.SkipTraceFeeBalance), ct);
        var withAdvice = (await db.CashNonCashAdvices.AsNoTracking().Where(a => a.CashNonCashRunId == runId && a.LenderId == lenderId)
            .Select(a => a.LoanId).Distinct().ToListAsync(ct)).ToHashSet();
        var byLoan = transactions.ToLookup(t => t.LoanId);

        var lines = new List<LoanDetailLine>();
        foreach (var c in closing)
        {
            var before = opening.GetValueOrDefault(c.LoanId) ?? BalanceTotals.Zero; // loaded during the day: starts from 0
            var after = new BalanceTotals(c.PrincipalBalance, c.InterestBalance, c.LateFeeBalance, c.ReturnedFeeBalance, c.SkipTraceFeeBalance);
            var rows = byLoan[c.LoanId].ToList();
            var advice = withAdvice.Contains(c.LoanId);
            if (rows.Count > 0 || before != after || advice)
                lines.Add(new LoanDetailLine(c.LoanId, c.LoanNumber, c.Account, before, rows, after, advice));
        }
        return lines.OrderBy(l => l.LoanNumber, StringComparer.Ordinal).ToList();
    }

    public static string ViewName(LoanDetailView view) => view switch
    {
        LoanDetailView.CashActivity => "Loans with cash activity",
        LoanDetailView.Advices => "Loans with advices",
        _ => "Every loan that changed",
    };

    public async Task ReviewAsync(int adviceId, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        if (!await CanReviewAsync(ct)) throw new FieldPermissionException(["mark cash/non-cash advices reviewed"]);
        var text = note?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Write down what caused the advice before marking it reviewed.");
        if (text.Length > 1000) throw new ValidationException("The note can be at most 1000 characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var advice = await db.CashNonCashAdvices.SingleOrDefaultAsync(a => a.CashNonCashAdviceId == adviceId, ct)
            ?? throw new ValidationException("This advice isn't on file.");
        if (advice.Status == AdviceStatuses.Reviewed) throw new ValidationException("This advice has already been reviewed.");
        db.Entry(advice).Property(a => a.RowVersion).OriginalValue = rowVersion;
        advice.Status = AdviceStatuses.Reviewed;
        advice.ReviewNote = text;
        advice.ReviewedByUserId = currentUser.UserId;
        advice.ReviewedAtUtc = clock.GetUtcNow().UtcDateTime;

        // Who reviewed it and when are recorded by the system, not typed in.
        using (allowances.Allow([
                   new(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.ReviewedByUserId)),
                   new(nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.ReviewedAtUtc))]))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// The lender's journal rows the run covers: for each loan, after the previous snapshot's last row and up to
    /// this one's (see LoanBalanceSnapshot.LastLoanTransactionId).
    /// </summary>
    private static IQueryable<LoanTransaction> Window(SlsDbContext db, CashNonCashRun run, int lenderId) =>
        from t in db.LoanTransactions.AsNoTracking()
        join now in db.LoanBalanceSnapshots.Where(s => s.BusinessDate == run.BusinessDate && s.LenderId == lenderId) on t.LoanId equals now.LoanId
        join before in db.LoanBalanceSnapshots.Where(s => s.BusinessDate == run.PreviousBusinessDate) on t.LoanId equals before.LoanId into earlier
        from before in earlier.DefaultIfEmpty()
        where t.LoanTransactionId <= now.LastLoanTransactionId && t.LoanTransactionId > (before == null ? 0 : before.LastLoanTransactionId)
        select t;

    private static async Task<BalanceTotals> TotalsAsync(IQueryable<LoanBalanceSnapshot> snapshots, CancellationToken ct)
    {
        var totals = await snapshots.GroupBy(_ => 1)
            .Select(g => new { P = g.Sum(s => s.PrincipalBalance), I = g.Sum(s => s.InterestBalance), F = g.Sum(s => s.LateFeeBalance), R = g.Sum(s => s.ReturnedFeeBalance), S = g.Sum(s => s.SkipTraceFeeBalance) })
            .SingleOrDefaultAsync(ct);
        return totals is null ? BalanceTotals.Zero : new(totals.P, totals.I, totals.F, totals.R, totals.S);
    }

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the cash/non-cash report"]);
    }

    public static string SourceName(string? source) => source switch
    {
        PaymentSources.Ach => "ACH",
        PaymentSources.Check => "Check",
        PaymentSources.Other => "Other",
        _ => "",
    };

    public static string TypeName(string type) => type switch
    {
        TransactionTypes.Load => "Loans loaded",
        TransactionTypes.Payment => "Payments",
        TransactionTypes.Reversal => "Payment reversals",
        TransactionTypes.Forgive => "Forgiveness (no cash)",
        TransactionTypes.ForgiveReversal => "Forgiveness reversed (no cash)",
        TransactionTypes.Interest => "Interest accrued",
        TransactionTypes.Recalc => "Recalculated (backdated changes)",
        TransactionTypes.LateFee => "Late fees charged",
        TransactionTypes.FeeWaive => "Fees waived",
        TransactionTypes.Fee => "Returned payment and skip tracing fees charged",
        TransactionTypes.Adjust => "Adjustments",
        _ => type,
    };

    public static string AdviceName(string type) => type switch
    {
        AdviceTypes.NoTransaction => "Balance changed, no transaction",
        AdviceTypes.NoBalanceChange => "Transaction, no balance change",
        AdviceTypes.AmountDiffers => "Amounts differ",
        _ => type,
    };

    public static byte[] AdvicesCsv(CashNonCashReport report) => Csv(
        ["Business date", "Lender", "Loan number", "Borrower account", "Balance", "Advice", "Balance change", "Transactions", "Difference",
         "Status", "Reviewed by", "Reviewed at (UTC)", "Review note"],
        report.Advices.Select(a => new[]
        {
            Day(report.Run.BusinessDate), report.LenderCode, a.LoanNumber, a.BorrowerAccountNumber ?? "", a.Advice.Balance, a.Advice.AdviceType,
            Amount(a.Advice.BalanceChange), Amount(a.Advice.TransactionTotal), Amount(a.Advice.Difference), a.Advice.Status, a.ReviewedBy ?? "",
            a.Advice.ReviewedAtUtc?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "", a.Advice.ReviewNote ?? "",
        }));

    public static byte[] TransactionsCsv(CashNonCashReport report, IEnumerable<TransactionLine> lines) => Csv(
        ["Business date", "Lender", "Transaction", "Loan number", "Type", "Source", "Effective date", "Posted at (UTC)", "Principal", "Interest",
         "Late fee", "Returned payment fee", "Skip tracing fee", "Note"],
        lines.Select(t => new[]
        {
            Day(report.Run.BusinessDate), report.LenderCode, t.LoanTransactionId.ToString(CultureInfo.InvariantCulture), t.LoanNumber, t.TransactionType,
            SourceName(t.Source), Day(t.EffectiveDate), t.PostedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Amount(t.Amounts.Principal), Amount(t.Amounts.Interest), Amount(t.Amounts.LateFee), Amount(t.Amounts.ReturnedFee), Amount(t.Amounts.SkipTraceFee), t.Note ?? "",
        }));

    /// <summary>One row per loan that changed, whatever view is chosen on the page.</summary>
    public static byte[] LoanDetailCsv(CashNonCashReport report, IEnumerable<LoanDetailLine> loans) => Csv(
        ["Business date", "Lender", "Loan number", "Borrower account",
         "Opening principal", "Opening interest", "Opening late fee",
         "Cash principal", "Cash interest", "Cash late fee",
         "Non-cash principal", "Non-cash interest", "Non-cash late fee",
         "Closing principal", "Closing interest", "Closing late fee", "Advice",
         "Opening returned payment fee", "Opening skip tracing fee", "Cash returned payment fee", "Cash skip tracing fee",
         "Non-cash returned payment fee", "Non-cash skip tracing fee", "Closing returned payment fee", "Closing skip tracing fee"],
        loans.Select(l => new[]
        {
            Day(report.Run.BusinessDate), report.LenderCode, l.LoanNumber, l.BorrowerAccountNumber ?? "",
            Amount(l.Opening.Principal), Amount(l.Opening.Interest), Amount(l.Opening.LateFee),
            Amount(l.Cash.Principal), Amount(l.Cash.Interest), Amount(l.Cash.LateFee),
            Amount(l.NonCash.Principal), Amount(l.NonCash.Interest), Amount(l.NonCash.LateFee),
            Amount(l.Closing.Principal), Amount(l.Closing.Interest), Amount(l.Closing.LateFee), l.HasAdvice ? "Yes" : "",
            Amount(l.Opening.ReturnedFee), Amount(l.Opening.SkipTraceFee), Amount(l.Cash.ReturnedFee), Amount(l.Cash.SkipTraceFee),
            Amount(l.NonCash.ReturnedFee), Amount(l.NonCash.SkipTraceFee), Amount(l.Closing.ReturnedFee), Amount(l.Closing.SkipTraceFee),
        }));

    private static string Day(DateOnly d) => ReportCsv.Day(d);

    private static string Amount(decimal value) => ReportCsv.Amount(value);

    private static byte[] Csv(string[] header, IEnumerable<string[]> rows) => ReportCsv.Build(header, rows);
}
