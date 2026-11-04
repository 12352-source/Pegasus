using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.LoanLoad;

/// <summary>An agency a keyed-in loan can be recorded as coming from: one of the active API clients.</summary>
public sealed record AgencyChoice(int ApiClientId, string Name, string AgencyCode);

/// <summary>A loan program, with what the form needs to fill in a loan for it.</summary>
public sealed record ProgramChoice(string LenderCode, string LenderName, string LoanTypeCode, string ProgramName,
    decimal MinimumPaymentAmount, int MaximumRepaymentTermMonths);

/// <summary>
/// Keying loans in on the Loan Entry page (Q-80, R-30): runs the Loan Load API's own load, so the checks,
/// duplicate protection, person matching and batch log are the same. Unlike the API, records are stamped with
/// the staff member, who needs Loan Load Batch › Add new records.
/// </summary>
public class LoanEntryService(
    LoanLoadService loads, IFieldPermissionService permissions, SaveAllowances allowances, IDbContextFactory<SlsDbContext> dbFactory)
{
    /// <summary>
    /// What a load adds and changes (LoanLoadService). The Loan Entry permission allows all of it, but only during
    /// a load: it doesn't let the user add loans or people anywhere else.
    /// </summary>
    private static readonly FieldKey[] LoadChanges =
    [
        .. new[]
        {
            nameof(Person), nameof(PersonAddress), nameof(PersonPhone), nameof(Loan), nameof(LoanParty),
            nameof(PaymentTerm), nameof(LoanLoadResult), nameof(LoanTransaction),
        }.Select(entity => new FieldKey(entity, FieldCatalog.CreateField)),
        new(nameof(Loan), nameof(Loan.CurrentPaymentTermId)), // set once the term is saved
        .. new[]
        {
            nameof(LoanLoadBatch.LoadedCount), nameof(LoanLoadBatch.DuplicateCount), nameof(LoanLoadBatch.RejectedCount),
            nameof(LoanLoadBatch.CompletedAtUtc),
        }.Select(field => new FieldKey(nameof(LoanLoadBatch), field)),
    ];

    public async Task<bool> CanEnterAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanCreate(nameof(LoanLoadBatch));

    public async Task<List<AgencyChoice>> AgenciesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ApiClients.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.AgencyCode).ThenBy(c => c.Name)
            .Select(c => new AgencyChoice(c.ApiClientId, c.Name, c.AgencyCode)).ToListAsync(ct);
    }

    public async Task<List<ProgramChoice>> ProgramsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanPrograms.AsNoTracking().OrderBy(p => p.Lender.LenderCode).ThenBy(p => p.LoanTypeCode)
            .Select(p => new ProgramChoice(p.Lender.LenderCode, p.Lender.LenderName, p.LoanTypeCode, p.LoanProgramName,
                p.MinimumPaymentAmount, p.MaximumRepaymentTermMonths))
            .ToListAsync(ct);
    }

    /// <summary>Loads the batch as if the agency of <paramref name="apiClientId"/> had sent it.</summary>
    public async Task<LoanLoadResponse> LoadAsync(LoanLoadRequest request, int apiClientId, CancellationToken ct = default)
    {
        if (!await CanEnterAsync(ct))
            throw new FieldPermissionException(["key in loans (Loan Load Batch › Add new records)"]);
        var problems = LoanLoadService.CheckBatch(request);
        if (problems.Count > 0) throw new ValidationException(problems.Select(e => $"{(e.Field.Length > 0 ? e.Field + " " : "")}{e.Message}.").ToList());

        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (!await db.ApiClients.AnyAsync(c => c.ApiClientId == apiClientId && c.IsActive, ct))
                throw new ValidationException("Pick the agency the loans come from.");
        }

        using (allowances.Allow(LoadChanges))
            return await loads.LoadAsync(request, apiClientId, ct);
    }

    /// <summary>A batch in the API's JSON format. The error says where it couldn't be read, never what it held.</summary>
    public static LoanLoadRequest ParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ValidationException("Paste a batch in the Loan Load API's JSON format.");
        try
        {
            return JsonSerializer.Deserialize<LoanLoadRequest>(json, JsonSerializerOptions.Web)
                ?? throw new ValidationException("The JSON is empty (null).");
        }
        catch (JsonException ex)
        {
            var where = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "" : $" at {ex.Path[2..]}";
            throw new ValidationException($"The JSON couldn't be read near line {(ex.LineNumber ?? 0) + 1}{where}: check for a missing comma, quote or bracket, or text where a number or date should be.");
        }
    }
}
