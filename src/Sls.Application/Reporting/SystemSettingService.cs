using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <param name="Problem">Why a typed value isn't allowed, or null if it is.</param>
public sealed record SettingDefinition(string Key, string Label, string Description, string Default, Func<string, string?> Problem);

public sealed record SettingView(SettingDefinition Definition, string Value, bool IsDefault);

/// <summary>
/// System-wide business settings (R-32, docs/02-data-model.md "SystemSetting"). Each setting's type and default
/// live here; a row in the table only overrides the default, so nothing needs seeding. Administrators only.
/// </summary>
public class SystemSettingService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public const string BusinessDayCutoff = "BusinessDayCutoff";
    public const string ScraPaidOffDays = "ScraPaidOffDays";
    public const string ScraMaxRecordsPerFile = "ScraMaxRecordsPerFile";

    public static readonly IReadOnlyList<SettingDefinition> Definitions =
    [
        new(BusinessDayCutoff, "Business day cutoff",
            "When the business day ends, as a 24-hour time (HH:mm) in the business time zone. Each day starts at the previous "
            + "day's cutoff; anything posted after it counts for the next business day. 00:00 is midnight.",
            "00:00", v => TryParseTime(v, out _) ? null : "Enter a 24-hour time like 17:00."),
        new(ScraPaidOffDays, "SCRA check: days after payoff",
            "How many days after a loan is paid off its borrower is still sent in the SCRA request file to the Department of Defense "
            + "(Q-105; HELMS SCRACERT_0BALDAYS). Borrowers with an active loan are always sent.",
            "365", v => WholeNumber(v, 0, 3650)),
        new(ScraMaxRecordsPerFile, "SCRA check: records per file",
            "The most borrowers in one SCRA request file; more make more files (Q-105; HELMS SCRACERT_RECCOUNT).",
            "250000", v => WholeNumber(v, 1, 1_000_000)),
    ];

    private static string? WholeNumber(string value, int min, int max) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? null : $"Enter a whole number from {min:N0} to {max:N0}.";

    public async Task<int> IntAsync(string key, CancellationToken ct = default) =>
        int.Parse(await GetAsync(key, ct), CultureInfo.InvariantCulture);

    public static bool TryParseTime(string value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public async Task<List<SettingView>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.SettingKey, s => s.Value, ct);
        return Definitions.Select(d => rows.TryGetValue(d.Key, out var v) ? new SettingView(d, v, false) : new SettingView(d, d.Default, true)).ToList();
    }

    public async Task<string> GetAsync(string key, CancellationToken ct = default)
    {
        var definition = Find(key);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.SystemSettings.AsNoTracking().Where(s => s.SettingKey == key).Select(s => s.Value).SingleOrDefaultAsync(ct)
            ?? definition.Default;
    }

    public async Task<TimeOnly> BusinessDayCutoffAsync(CancellationToken ct = default) =>
        TryParseTime(await GetAsync(BusinessDayCutoff, ct), out var time) ? time : TimeOnly.MinValue;

    /// <summary>Saves a value. Blank puts the setting back to its default.</summary>
    public async Task SaveAsync(string key, string? value, CancellationToken ct = default)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).IsAdmin) throw new FieldPermissionException(["change settings (administrators only)"]);
        var definition = Find(key);
        var text = value?.Trim() ?? "";
        if (text.Length > 0 && definition.Problem(text) is { } problem) throw new ValidationException(problem);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.SystemSettings.SingleOrDefaultAsync(s => s.SettingKey == key, ct);
        if (text.Length == 0)
        {
            if (row is not null) db.SystemSettings.Remove(row);
        }
        else if (row is null) db.SystemSettings.Add(new SystemSetting { SettingKey = key, Value = text });
        else row.Value = text;
        await db.SaveChangesAsync(ct);
    }

    private static SettingDefinition Find(string key) =>
        Definitions.FirstOrDefault(d => d.Key == key) ?? throw new ArgumentException($"There's no setting called {key}.");
}
