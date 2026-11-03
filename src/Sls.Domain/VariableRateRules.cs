namespace Sls.Domain;

/// <summary>
/// A variable rate schedule's entries must run back to back: no overlaps and no missing days
/// between entries (docs/02-data-model.md). Only the last entry may be open-ended.
/// </summary>
public static class VariableRateRules
{
    /// <summary>The rate in effect on <paramref name="date"/>, or null if no entry covers it.</summary>
    public static decimal? RateOn(IEnumerable<VariableRateEntry> entries, DateOnly date) =>
        entries.Where(e => e.StartDate <= date && (e.EndDate is null || e.EndDate >= date))
            .Select(e => (decimal?)e.Rate).FirstOrDefault();

    public static List<string> FindProblems(IEnumerable<VariableRateEntry> entries)
    {
        var problems = new List<string>();
        var sorted = entries.OrderBy(e => e.StartDate).ToList();

        foreach (var e in sorted)
        {
            if (e.EndDate < e.StartDate) problems.Add($"The entry starting {e.StartDate:yyyy-MM-dd} ends before it starts.");
            if (e.Rate < 0) problems.Add($"The entry starting {e.StartDate:yyyy-MM-dd} has a negative rate.");
        }

        for (var i = 1; i < sorted.Count; i++)
        {
            var previous = sorted[i - 1];
            var next = sorted[i];
            if (previous.EndDate is null || previous.EndDate >= next.StartDate)
            {
                var ends = previous.EndDate is { } end ? $"runs to {end:yyyy-MM-dd}" : "has no end date";
                problems.Add($"The entry starting {previous.StartDate:yyyy-MM-dd} {ends}, so it overlaps the entry starting {next.StartDate:yyyy-MM-dd}.");
            }
            else if (previous.EndDate.Value.AddDays(1) != next.StartDate)
            {
                problems.Add($"No rate from {previous.EndDate.Value.AddDays(1):yyyy-MM-dd} to {next.StartDate.AddDays(-1):yyyy-MM-dd}. "
                    + "Each entry must start the day after the previous one ends.");
            }
        }
        return problems;
    }
}
