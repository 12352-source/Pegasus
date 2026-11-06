using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.LoanLoad;

/// <param name="AppUserId">The user its account changes are saved as (Q-101). Null only for a key made before Q-101 that has no update switch yet.</param>
public sealed record ApiClientSummary(int ApiClientId, string Name, string AgencyCode, string KeyPrefix, bool IsActive, DateTime? LastUsedAtUtc,
    bool CanLoadLoans = true, bool CanViewAccounts = false, bool CanUpdateContact = false, bool CanUpdateAch = false, int? AppUserId = null);

/// <summary>What an API key may do (Q-101). Null leaves a switch as it is.</summary>
public sealed record ApiAccessChange(bool? LoadLoans = null, bool? ViewAccounts = null, bool? UpdateContact = null, bool? UpdateAch = null);

/// <summary>Systems allowed to call the API, what each may do, and checking their keys (Q-21, Q-101).</summary>
public class ApiClientService(IDbContextFactory<SlsDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>The AdLogin prefix of the users API keys act as. A colon can't appear in a Windows sign-in name.</summary>
    public const string UserLoginPrefix = "API:";

    /// <summary>
    /// Adds a client for an agency (R-29) and returns its new key. The key is shown this once and never
    /// stored. Several keys may share an agency code, e.g. a replacement key. A new key may only load
    /// loans until <see cref="SetAccessAsync"/> switches more on.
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
        var client = new ApiClient { Name = name, AgencyCode = agencyCode, KeyHash = ApiKeys.Hash(key), KeyPrefix = ApiKeys.DisplayPrefix(key) };
        db.ApiClients.Add(client);
        await db.SaveChangesAsync(ct);
        await EnsureUserAsync(db, client, ct);
        return key;
    }

    /// <summary>Switches what a key may do on or off (Q-101). Gives the key its own user first if it has none.</summary>
    public async Task<ApiClientSummary> SetAccessAsync(string name, ApiAccessChange change, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var client = await db.ApiClients.SingleOrDefaultAsync(c => c.Name == name.Trim(), ct)
            ?? throw new ArgumentException($"There's no API client named {name}.");
        client.CanLoadLoans = change.LoadLoans ?? client.CanLoadLoans;
        client.CanViewAccounts = change.ViewAccounts ?? client.CanViewAccounts;
        client.CanUpdateContact = change.UpdateContact ?? client.CanUpdateContact;
        client.CanUpdateAch = change.UpdateAch ?? client.CanUpdateAch;
        await db.SaveChangesAsync(ct);
        await EnsureUserAsync(db, client, ct);
        return Summarize(client);
    }

    /// <summary>
    /// The key's own user, so the audit history names the caller (Q-101). Inactive: it can't sign in to the website
    /// and has no field permissions; each account-access call allows exactly the fields it changes.
    /// </summary>
    private static async Task EnsureUserAsync(SlsDbContext db, ApiClient client, CancellationToken ct)
    {
        if (client.AppUserId is not null) return;
        var display = "API: " + client.Name;
        var user = new AppUser
        {
            AdLogin = $"{UserLoginPrefix}{client.ApiClientId}", DisplayName = display.Length > 100 ? display[..100] : display, IsActive = false,
        };
        db.AppUsers.Add(user);
        await db.SaveChangesAsync(ct);
        client.AppUserId = user.UserId;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The active client this key belongs to, or null.</summary>
    public async Task<ApiClientSummary?> AuthenticateAsync(string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) return null;
        var hash = ApiKeys.Hash(key.Trim());

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var client = await db.ApiClients.AsNoTracking().Where(c => c.KeyHash == hash && c.IsActive).SingleOrDefaultAsync(ct);
        if (client is null) return null;

        // Bookkeeping, not an edit, so it skips the audit trail.
        var now = clock.GetUtcNow().UtcDateTime;
        await db.ApiClients.Where(c => c.ApiClientId == client.ApiClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAtUtc, now), ct);
        return Summarize(client);
    }

    public async Task<List<ApiClientSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await db.ApiClients.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(Summarize).ToList();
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

    private static ApiClientSummary Summarize(ApiClient c) => new(c.ApiClientId, c.Name, c.AgencyCode, c.KeyPrefix, c.IsActive, c.LastUsedAtUtc,
        c.CanLoadLoans, c.CanViewAccounts, c.CanUpdateContact, c.CanUpdateAch, c.AppUserId);
}
