using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

/// <summary>Every field's help bubble text (Q-67), by entity and field.</summary>
public sealed record FieldHelpTexts(IReadOnlyDictionary<FieldKey, string> Texts)
{
    public static readonly FieldHelpTexts None = new(new Dictionary<FieldKey, string>());

    public string? Find(string entity, string field) => Texts.GetValueOrDefault(new FieldKey(entity, field));
}

/// <summary>Holds the help text for the whole site between reads. A singleton.</summary>
public sealed class FieldHelpCache
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    internal (FieldHelpTexts Texts, DateTimeOffset LoadedAt)? Current { get; set; }
}

/// <summary>
/// Reads the FieldHelp table, which db/field-help.sql loads. Read at most every
/// <see cref="FieldHelpCache.CacheFor"/>, so a re-run script shows up after a page reload.
/// </summary>
public class FieldHelpService(IDbContextFactory<SlsDbContext> dbFactory, FieldHelpCache cache, TimeProvider clock)
{
    public async Task<FieldHelpTexts> GetAsync(CancellationToken ct = default)
    {
        if (cache.Current is { } current && clock.GetUtcNow() - current.LoadedAt < FieldHelpCache.CacheFor) return current.Texts;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.FieldHelp.AsNoTracking().ToListAsync(ct);
        var texts = new FieldHelpTexts(rows.ToDictionary(h => new FieldKey(h.EntityName, h.FieldName), h => h.HelpText));
        cache.Current = (texts, clock.GetUtcNow());
        return texts;
    }
}
