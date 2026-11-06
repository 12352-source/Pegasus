using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public sealed record BalanceTotals(decimal Principal, decimal Interest, decimal LateFee)
{
    public static readonly BalanceTotals Zero = new(0, 0, 0);
    public static BalanceTotals operator +(BalanceTotals a, BalanceTotals b) => new(a.Principal + b.Principal, a.Interest + b.Interest, a.LateFee + b.LateFee);
}

/// <param name="Source">For cash lines, the payment source (ACH, check, other).</param>
public sealed record ActivityLine(string TransactionType, string? Source, int Count, BalanceTotals Amounts)
{
    public bool IsCash => TransactionTypes.IsCash(TransactionType);
}

public sealed record AdviceLine(CashNonCashAdvice Advice, string LoanNumber, string? BorrowerAccountNumber, string? ReviewedBy);

public sealed record TransactionLine(
    long LoanTransactionId, string LoanNumber, string TransactionType, string? Source, DateOnly EffectiveDate, DateTime PostedAtUtc,
    BalanceTotals Amounts, string? Note);

public sealed record CashNonCashReport(
    CashNonCashRun Run, string LenderCode, string LenderName, BalanceTotals Opening, IReadOnlyList<ActivityLine> Activity,
    BalanceTotals Closing, IReadOnlyList<AdviceLine> Advices)
{
    public BalanceTotals ActivityTotal => Activity.Aggregate(BalanceTotals.Zero, (sum, line) => sum + line.Amounts);

    /// <summary>Opening + activity = closing for the lender as a whole. False whenever there are advices.</summary>
    public bool AddsUp => Run.IsBaseline || Opening + ActivityTotal == Closing;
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
                        Principal = g.Sum(t => t.PrincipalChange), Interest = g.Sum(t => t.InterestChange), LateFee = g.Sum(t => t.LateFeeChange) })
                    .ToListAsync(ct))
                .Select(a => new ActivityLine(a.TransactionType, TransactionTypes.IsCash(a.TransactionType) ? a.Source : null, a.Count,
                    new BalanceTotals(a.Principal, a.Interest, a.LateFee)))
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
            .Select(t => new TransactionLine(t.LoanTransactionId, t.Loan.LoanNumber, t.TransactionType,
                t.Payment == null ? null : t.Payment.PaymentSource, t.EffectiveDate, t.CreatedAtUtc,
                new BalanceTotals(t.PrincipalChange, t.InterestChange, t.LateFeeChange), t.Note))
            .ToListAsync(ct);
    }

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
            .Select(g => new { P = g.Sum(s => s.PrincipalBalance), I = g.Sum(s => s.InterestBalance), F = g.Sum(s => s.LateFeeBalance) })
            .SingleOrDefaultAsync(ct);
        return totals is null ? BalanceTotals.Zero : new(totals.P, totals.I, totals.F);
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
        TransactionTypes.Interest => "Interest accrued",
        TransactionTypes.Recalc => "Recalculated (backdated changes)",
        TransactionTypes.LateFee => "Late fees charged",
        TransactionTypes.FeeWaive => "Late fees waived",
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
         "Late fee", "Note"],
        lines.Select(t => new[]
        {
            Day(report.Run.BusinessDate), report.LenderCode, t.LoanTransactionId.ToString(CultureInfo.InvariantCulture), t.LoanNumber, t.TransactionType,
            SourceName(t.Source), Day(t.EffectiveDate), t.PostedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Amount(t.Amounts.Principal), Amount(t.Amounts.Interest), Amount(t.Amounts.LateFee), t.Note ?? "",
        }));

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Amount(decimal value) => value.ToString("0.00####", CultureInfo.InvariantCulture);

    private static byte[] Csv(string[] header, IEnumerable<string[]> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows.Prepend(header))
            sb.Append(string.Join(",", row.Select(Quote))).Append("\r\n");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(); // the BOM makes Excel read it as UTF-8

        // Quotes a value, and stops Excel treating text that starts with = + - @ (or a tab or carriage return before one) as a formula.
        static string Quote(string value)
        {
            if (value.Length > 0 && "=+-@\t\r".Contains(value[0]) && !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
