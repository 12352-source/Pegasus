using Microsoft.EntityFrameworkCore;
using Sls.Domain;

namespace Sls.Infrastructure;

/// <summary>
/// Hands out the next account / loan number from the database sequences. Sequences never
/// reuse a value, so a failed load may leave a gap; that is expected.
/// </summary>
public class NumberAssigner(SlsDbContext db)
{
    public async Task<string> NextAccountNumberAsync(CancellationToken ct = default) =>
        AccountNumbers.FromCounter(await NextAsync(SlsDbContext.AccountNumberSequence, ct));

    public async Task<string> NextLoanNumberAsync(CancellationToken ct = default) =>
        LoanNumbers.FromCounter(await NextAsync(SlsDbContext.LoanNumberSequence, ct));

    // ToList, not Single: Single makes EF wrap the query in a subquery, and SQL Server doesn't allow
    // NEXT VALUE FOR inside one. The sequence name is one of our own constants, never user input.
    private async Task<long> NextAsync(string sequence, CancellationToken ct) =>
#pragma warning disable EF1002
        (await db.Database.SqlQueryRaw<long>($"SELECT NEXT VALUE FOR [dbo].[{sequence}] AS [Value]").ToListAsync(ct)).Single();
#pragma warning restore EF1002
}
