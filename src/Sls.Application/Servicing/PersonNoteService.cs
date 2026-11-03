using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="WrittenAt">In the business time zone (<see cref="BusinessClock.ZoneId"/>).</param>
public sealed record NoteLine(
    int PersonNoteId, DateTime WrittenAt, string Author, int PersonId, string AccountNumber, string PersonName,
    int? LoanId, string? LoanNumber, string NoteText);

/// <summary>
/// Freeform notes about a person (Q-66): the Notes tabs on the People and Loans pages. Notes are
/// permanent, so there is no edit or delete; PermissionGuard refuses those for everyone but SYSTEM.
/// </summary>
public class PersonNoteService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, BusinessClock business)
{
    /// <summary>The person's notes, newest first, including those tied to one of their loans.</summary>
    public Task<List<NoteLine>> ForPersonAsync(int personId, CancellationToken ct = default) =>
        ListAsync(notes => notes.Where(n => n.PersonId == personId), ct);

    /// <summary>The notes tied to this loan, newest first, whichever of its people they're about.</summary>
    public Task<List<NoteLine>> ForLoanAsync(int loanId, CancellationToken ct = default) =>
        ListAsync(notes => notes.Where(n => n.LoanId == loanId), ct);

    public async Task<int> AddAsync(int personId, int? loanId, string? text, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(PersonNote))) throw new FieldPermissionException(["add Person Note records"]);

        text = text?.Trim() ?? "";
        var problems = new List<string>();
        if (text.Length == 0) problems.Add("Type the note.");
        else if (text.Length > PersonNote.MaxLength) problems.Add($"A note can be at most {PersonNote.MaxLength:N0} characters. This one has {text.Length:N0}.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.People.AnyAsync(p => p.PersonId == personId, ct)) throw new ValidationException("This person isn't on file.");
        if (loanId is { } id && !await db.LoanParties.AnyAsync(p => p.PersonId == personId && p.LoanId == id, ct))
            throw new ValidationException("That loan isn't one of this person's loans.");

        var note = new PersonNote { PersonId = personId, LoanId = loanId, NoteText = text };
        db.PersonNotes.Add(note);
        await EntityEditing.SaveAsync(db, ct);
        return note.PersonNoteId;
    }

    private async Task<List<NoteLine>> ListAsync(Func<IQueryable<PersonNote>, IQueryable<PersonNote>> filter, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(nameof(PersonNote), nameof(PersonNote.NoteText))) throw new FieldPermissionException(["view Person Note records"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await (
                from n in filter(db.PersonNotes.AsNoTracking())
                join u in db.AppUsers on n.CreatedByUserId equals u.UserId
                orderby n.CreatedAtUtc descending, n.PersonNoteId descending
                select new
                {
                    n.PersonNoteId, n.CreatedAtUtc, u.DisplayName, n.PersonId, n.Person.AccountNumber, n.Person.FirstName, n.Person.LastName,
                    n.LoanId, LoanNumber = n.Loan != null ? n.Loan.LoanNumber : null, n.NoteText,
                })
            .ToListAsync(ct);
        return rows.Select(r => new NoteLine(r.PersonNoteId, business.ToBusinessTime(r.CreatedAtUtc), r.DisplayName, r.PersonId,
            r.AccountNumber, $"{r.FirstName} {r.LastName}", r.LoanId, r.LoanNumber, r.NoteText)).ToList();
    }
}
