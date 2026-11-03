using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.LoanLoad;

public sealed record ApiClientSummary(int ApiClientId, string Name, string AgencyCode, string KeyPrefix, bool IsActive, DateTime? LastUsedAtUtc);

/// <summary>Systems allowed to call the Loan Load API, and checking their keys (Q-21).</summary>
public class ApiClientService(IDbContextFactory<SlsDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>
    /// Adds a client for an agency (R-29) and returns its new key. The key is shown this once and never
    /// stored. Several keys may share an agency code, e.g. a replacement key.
    /// </summary>
    public async Task<string> CreateAsync(string name, string agencyCode, CancellationToken ct = default)
    {
        name = name.Trim();
        agencyCode = agencyCode.Trim().ToUpperInvariant();
        if (name.Length is 0 or > 100) throw new ArgumentException("Give the client a name of 1 to 100 characters.");
        if (agencyCode.Length is 0 or > 10 || !agencyCode.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)))
            throw new ArgumentException("Give the agency code as 1 to 10 letters and digits, e.g. TXHEF.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.ApiClients.AnyAsync(c => c.Name == name, ct)) throw new ArgumentException($"There's already an API client named {name}.");

        var key = ApiKeys.Generate();
        db.ApiClients.Add(new ApiClient { Name = name, AgencyCode = agencyCode, KeyHash = ApiKeys.Hash(key), KeyPrefix = ApiKeys.DisplayPrefix(key) });
        await db.SaveChangesAsync(ct);
        return key;
    }

    /// <summary>The active client this key belongs to, or null.</summary>
    public async Task<ApiClientSummary?> AuthenticateAsync(string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) return null;
        var hash = ApiKeys.Hash(key.Trim());

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var client = await db.ApiClients.AsNoTracking().Where(c => c.KeyHash == hash && c.IsActive)
            .Select(c => new ApiClientSummary(c.ApiClientId, c.Name, c.AgencyCode, c.KeyPrefix, c.IsActive, c.LastUsedAtUtc))
            .SingleOrDefaultAsync(ct);
        if (client is null) return null;

        // Bookkeeping, not an edit, so it skips the audit trail.
        var now = clock.GetUtcNow().UtcDateTime;
        await db.ApiClients.Where(c => c.ApiClientId == client.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAtUtc, now), ct);
        return client;
    }

    public async Task<List<ApiClientSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ApiClients.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new ApiClientSummary(c.ApiClientId, c.Name, c.AgencyCode, c.KeyPrefix, c.IsActive, c.LastUsedAtUtc)).ToListAsync(ct);
    }

    /// <summary>Switches a key off. Its history stays.</summary>
    public async Task DeactivateAsync(string name, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var client = await db.ApiClients.SingleOrDefaultAsync(c => c.Name == name.Trim(), ct)
            ?? throw new ArgumentException($"There's no API client named {name}.");
        client.IsActive = false;
        await db.SaveChangesAsync(ct);
    }
}
