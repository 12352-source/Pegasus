using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

/// <param name="OpenEndedRate">The rate of the entry with no end date: the one new days get.</param>
public sealed record RateScheduleSummary(Guid VariableRateScheduleId, string Label, int EntryCount, decimal? OpenEndedRate, int LoanCount);

/// <summary>
/// The Variable Rates page. A schedule and its entries are saved together, because entries must
/// run back to back: ending the current rate and adding the next one is a single change.
/// </summary>
public class VariableRateService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<List<RateScheduleSummary>> SearchAsync(string? text, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.VariableRateSchedules.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();
            query = query.Where(s => s.Label.Contains(text));
        }
        return await query.OrderBy(s => s.Label)
            .Select(s => new RateScheduleSummary(s.VariableRateScheduleId, s.Label, s.Entries.Count,
                s.Entries.Where(e => e.EndDate == null).Select(e => (decimal?)e.Rate).FirstOrDefault(),
                db.Loans.Count(l => l.VariableRateScheduleId == s.VariableRateScheduleId)))
            .ToListAsync(ct);
    }

    /// <summary>The schedule with its entries in date order.</summary>
    public async Task<VariableRateSchedule?> GetAsync(Guid scheduleId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var schedule = await db.VariableRateSchedules.AsNoTracking().Include(s => s.Entries)
            .SingleOrDefaultAsync(s => s.VariableRateScheduleId == scheduleId, ct);
        schedule?.Entries.Sort((a, b) => a.StartDate.CompareTo(b.StartDate));
        return schedule;
    }

    /// <summary>
    /// Saves the schedule and makes its entries match <paramref name="edited"/>.Entries: entries with
    /// id 0 are added, missing ones deleted. Adds the schedule when its id is empty. Returns the id.
    /// </summary>
    public async Task<Guid> SaveAsync(VariableRateSchedule edited, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.VariableRateScheduleId == Guid.Empty;

        var schedule = isNew ? new VariableRateSchedule()
            : await db.VariableRateSchedules.Include(s => s.Entries).SingleOrDefaultAsync(s => s.VariableRateScheduleId == edited.VariableRateScheduleId, ct)
              ?? throw new ValidationException("This rate schedule has been deleted.");
        var entry = isNew ? db.VariableRateSchedules.Add(schedule) : db.Entry(schedule);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (schedule.Label.Length == 0) problems.Add("Enter a label.");
        else if (await db.VariableRateSchedules.AnyAsync(s => s.Label == schedule.Label && s.VariableRateScheduleId != schedule.VariableRateScheduleId, ct))
            problems.Add($"A rate schedule labelled {schedule.Label} already exists.");
        EntityEditing.CheckColumnSizes(entry, problems);

        var existing = schedule.Entries.ToDictionary(e => e.VariableRateEntryId);
        var kept = new List<VariableRateEntry>();
        foreach (var e in edited.Entries)
        {
            var isNewEntry = e.VariableRateEntryId == 0;
            if (!isNewEntry && !existing.Remove(e.VariableRateEntryId, out _))
                throw new ValidationException(ValidationException.ChangedByOthers); // removed by someone else meanwhile
            var target = isNewEntry ? new VariableRateEntry { Schedule = schedule }
                : schedule.Entries.Single(x => x.VariableRateEntryId == e.VariableRateEntryId);
            var targetEntry = isNewEntry ? db.VariableRateEntries.Add(target) : db.Entry(target);
            EntityEditing.CopyEdits(targetEntry, e, set, isNewEntry);
            target.VariableRateScheduleId = schedule.VariableRateScheduleId; // a new schedule's id is assigned on Add
            EntityEditing.CheckColumnSizes(targetEntry, problems);
            kept.Add(target);
        }
        db.VariableRateEntries.RemoveRange(existing.Values);

        problems.AddRange(VariableRateRules.FindProblems(kept));
        EntityEditing.ThrowIfAny(problems.Distinct().ToList());
        await EntityEditing.SaveAsync(db, ct);
        return schedule.VariableRateScheduleId;
    }

    /// <summary>Deletes the schedule and its entries. Refused once loans use it.</summary>
    public async Task DeleteAsync(Guid scheduleId, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var schedule = await db.VariableRateSchedules.Include(s => s.Entries).SingleOrDefaultAsync(s => s.VariableRateScheduleId == scheduleId, ct);
        if (schedule is null) return;
        if (await db.Loans.AnyAsync(l => l.VariableRateScheduleId == scheduleId, ct))
            throw new ValidationException("Loans use this rate schedule, so it can't be deleted.");
        if (await db.LoanPrograms.AnyAsync(p => p.VariableRateScheduleId == scheduleId, ct))
            throw new ValidationException("A loan program uses this rate schedule, so it can't be deleted.");

        db.Entry(schedule).Property(s => s.RowVersion).OriginalValue = rowVersion;
        db.VariableRateEntries.RemoveRange(schedule.Entries);
        db.VariableRateSchedules.Remove(schedule);
        await EntityEditing.SaveAsync(db, ct);
    }
}
