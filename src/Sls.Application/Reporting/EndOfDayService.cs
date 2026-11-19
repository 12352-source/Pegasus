using System.Data;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public sealed record EndOfDayResult(int? CashNonCashRunId, DateOnly BusinessDate, bool AlreadyDone, bool IsBaseline, int LoanCount, int AdviceCount);

/// <summary>
/// The end-of-day job (Sls.Jobs.EndOfDay, docs/09-reports.md): snapshots every loan's balances and checks that
/// yesterday's snapshot + the day's journal rows = today's, for principal, interest and late fees. Anything else
/// is an advice. The run, snapshots and advices are saved together. Runs as SYSTEM.
/// </summary>
public class EndOfDayService(
    IDbContextFactory<SlsDbContext> dbFactory, TimeProvider clock, BusinessClock business, SystemSettingService settings)
{
    private sealed record Balances(int LoanId, int LenderId, decimal Principal, decimal Interest, decimal LateFee, decimal ReturnedFee, decimal SkipTraceFee);

    private sealed record Activity(
        int LoanId, decimal Principal, decimal Interest, decimal LateFee, decimal ReturnedFee, decimal SkipTraceFee,
        int PrincipalRows, int InterestRows, int LateFeeRows, int ReturnedFeeRows, int SkipTraceFeeRows, long LastId);

    /// <summary>The business day that ended at the latest cutoff, or nothing if it's already been checked.</summary>
    public async Task<EndOfDayResult> RunAsync(CancellationToken ct = default)
    {
        var (day, cutoffLocal) = CashNonCashRules.LastEndedDay(business.Now, await settings.BusinessDayCutoffAsync(ct));
        return await RunAsync(day, business.ToUtc(cutoffLocal), ct);
    }

    public async Task<EndOfDayResult> RunAsync(DateOnly businessDate, DateTime cutoffAtUtc, CancellationToken ct = default)
    {
        var started = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.CashNonCashRuns.AsNoTracking().FirstOrDefaultAsync(r => r.BusinessDate == businessDate, ct) is { } done)
            return new(done.CashNonCashRunId, businessDate, true, done.IsBaseline, done.LoanCount, done.AdviceCount);
        if (await db.CashNonCashRuns.AnyAsync(r => r.BusinessDate > businessDate, ct))
            throw new InvalidOperationException($"A business day after {businessDate:yyyy-MM-dd} has already been checked.");
        var previous = await db.CashNonCashRuns.AsNoTracking().Where(r => r.BusinessDate < businessDate)
            .OrderByDescending(r => r.BusinessDate).FirstOrDefaultAsync(ct);
        var previousDate = previous?.BusinessDate;

        // One consistent picture of the balances and the journal: a save in progress is wholly in it or wholly in tomorrow.
        List<Balances> loans;
        List<Activity> activity;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Snapshot, ct))
        {
            loans = await db.Loans.AsNoTracking()
                .Select(l => new Balances(l.LoanId, l.LenderId, l.PrincipalBalance, l.InterestAccrued, l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived,
                    l.ReturnedFeeAssessed - l.ReturnedFeePaid - l.ReturnedFeeWaived, l.SkipTraceFeeAssessed - l.SkipTraceFeePaid - l.SkipTraceFeeWaived))
                .ToListAsync(ct);
            activity = await (
                    from t in db.LoanTransactions
                    join s in db.LoanBalanceSnapshots.Where(s => s.BusinessDate == previousDate) on t.LoanId equals s.LoanId into before
                    from s in before.DefaultIfEmpty()
                    where t.LoanTransactionId > (s == null ? 0 : s.LastLoanTransactionId)
                    group t by t.LoanId into g
                    select new Activity(g.Key, g.Sum(t => t.PrincipalChange), g.Sum(t => t.InterestChange), g.Sum(t => t.LateFeeChange), g.Sum(t => t.ReturnedFeeChange), g.Sum(t => t.SkipTraceFeeChange),
                        g.Count(t => t.PrincipalChange != 0), g.Count(t => t.InterestChange != 0), g.Count(t => t.LateFeeChange != 0),
                        g.Count(t => t.ReturnedFeeChange != 0), g.Count(t => t.SkipTraceFeeChange != 0),
                        g.Max(t => t.LoanTransactionId)))
                .ToListAsync(ct);
            await tx.CommitAsync(ct);
        }
        var opening = previousDate is null
            ? []
            : await db.LoanBalanceSnapshots.AsNoTracking().Where(s => s.BusinessDate == previousDate).ToDictionaryAsync(s => s.LoanId, ct);
        var byLoan = activity.ToDictionary(a => a.LoanId);

        // The very first run only records balances: loans from before the journal have no transactions to explain them.
        var run = new CashNonCashRun
        {
            BusinessDate = businessDate, PreviousBusinessDate = previousDate, CutoffAtUtc = cutoffAtUtc, StartedAtUtc = started,
            IsBaseline = previous is null, LoanCount = loans.Count,
            LastLoanTransactionId = Math.Max(previous?.LastLoanTransactionId ?? 0, activity.Count == 0 ? 0 : activity.Max(a => a.LastId)),
        };
        db.CashNonCashRuns.Add(run);
        foreach (var loan in loans)
        {
            opening.TryGetValue(loan.LoanId, out var before);
            byLoan.TryGetValue(loan.LoanId, out var day);
            db.LoanBalanceSnapshots.Add(new LoanBalanceSnapshot
            {
                BusinessDate = businessDate, LoanId = loan.LoanId, LenderId = loan.LenderId,
                PrincipalBalance = loan.Principal, InterestBalance = loan.Interest, LateFeeBalance = loan.LateFee,
                ReturnedFeeBalance = loan.ReturnedFee, SkipTraceFeeBalance = loan.SkipTraceFee,
                LastLoanTransactionId = day?.LastId ?? before?.LastLoanTransactionId ?? 0,
            });
            if (run.IsBaseline) continue;

            Check(BalanceNames.Principal, loan.Principal - (before?.PrincipalBalance ?? 0), day?.Principal ?? 0, day?.PrincipalRows > 0);
            Check(BalanceNames.Interest, loan.Interest - (before?.InterestBalance ?? 0), day?.Interest ?? 0, day?.InterestRows > 0);
            Check(BalanceNames.LateFee, loan.LateFee - (before?.LateFeeBalance ?? 0), day?.LateFee ?? 0, day?.LateFeeRows > 0);
            Check(BalanceNames.ReturnedFee, loan.ReturnedFee - (before?.ReturnedFeeBalance ?? 0), day?.ReturnedFee ?? 0, day?.ReturnedFeeRows > 0);
            Check(BalanceNames.SkipTraceFee, loan.SkipTraceFee - (before?.SkipTraceFeeBalance ?? 0), day?.SkipTraceFee ?? 0, day?.SkipTraceFeeRows > 0);

            void Check(string balance, decimal change, decimal transactions, bool anyTransaction)
            {
                if (CashNonCashRules.Advice(change, transactions, anyTransaction) is not { } type) return;
                db.CashNonCashAdvices.Add(new CashNonCashAdvice
                {
                    Run = run, LoanId = loan.LoanId, LenderId = loan.LenderId, Balance = balance, AdviceType = type,
                    BalanceChange = change, TransactionTotal = transactions, Difference = change - transactions,
                });
                run.AdviceCount++;
            }
        }
        run.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct); // one transaction: the run, its snapshots and its advices, or nothing
        return new(run.CashNonCashRunId, businessDate, false, run.IsBaseline, run.LoanCount, run.AdviceCount);
    }
}
