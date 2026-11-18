using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record ScraBenefitLine(int BenefitId, byte[] RowVersion, DateOnly StartDate, DateOnly? EndDate, DateOnly RequestedDate, string? Note,
    bool IsCancelled, string? CancelReason, string RecordedBy, DateOnly RecordedOn);

/// <summary>Late fees already charged for payments due during a benefit: staff review them and waive any that shouldn't stand (nothing is automatic).</summary>
public sealed record ScraFeesToReview(int Count, decimal Amount);

/// <summary>
/// The SCRA benefit on a loan (docs/02-data-model.md, "SCRA benefit on a loan", Q-92, Q-152): recorded per loan when the servicemember asks. While it is in
/// effect, a missed payment due within its dates isn't charged a late fee (the delinquency job checks). The 6% cap isn't built.
/// </summary>
public class ScraBenefitService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, BusinessClock business)
{
    public const int MaxNoteLength = 300, MaxReasonLength = 200;

    public async Task<List<ScraBenefitLine>> ListAsync(int loanId, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(nameof(LoanScraBenefit), nameof(LoanScraBenefit.StartDate))) throw new FieldPermissionException(["see SCRA benefits"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.LoanScraBenefits.AsNoTracking().Where(b => b.LoanId == loanId).OrderByDescending(b => b.StartDate).ThenByDescending(b => b.LoanScraBenefitId).ToListAsync(ct);
        var userIds = rows.Select(b => b.CreatedByUserId).Distinct().ToList();
        var users = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        return [.. rows.Select(b => new ScraBenefitLine(b.LoanScraBenefitId, b.RowVersion, b.StartDate, b.EndDate, b.RequestedDate, b.Note, b.IsCancelled, b.CancelReason,
            users.GetValueOrDefault(b.CreatedByUserId) ?? "", DateOnly.FromDateTime(b.CreatedAtUtc)))];
    }

    /// <summary>Records a benefit. Needs Loan Scra Benefit › Add new records. Returns the fees already charged for payments due in the period.</summary>
    public async Task<ScraFeesToReview> AddAsync(int loanId, DateOnly start, DateOnly? end, DateOnly requested, string? note, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(LoanScraBenefit))) throw new FieldPermissionException(["record SCRA benefits (Loan Scra Benefit › Add new records)"]);
        var today = business.Today;
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var problems = new List<string>();
        if (start == default) problems.Add("Enter the date the benefit starts.");
        else if (start > today) problems.Add("The start date can't be in the future.");
        if (end is { } e && start != default && e < start) problems.Add("The end date can't be before the start date.");
        if (requested == default) problems.Add("Enter the date the servicemember's written request arrived.");
        else if (requested > today) problems.Add("The request date can't be in the future.");
        if (text is { Length: > MaxNoteLength }) problems.Add($"The note can be at most {MaxNoteLength} characters.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId).Select(l => new { l.LoanNumber, l.LoanOpenDate }).SingleOrDefaultAsync(ct)
            ?? throw new ValidationException("This loan isn't on file.");
        if (start <= loan.LoanOpenDate)
            throw new ValidationException($"Loan {loan.LoanNumber} was opened on {loan.LoanOpenDate:yyyy-MM-dd}. The benefit covers only service that began after the loan was opened (before that it was a scholarship, not a loan).");
        var existing = await db.LoanScraBenefits.AsNoTracking().Where(b => b.LoanId == loanId && !b.IsCancelled).Select(b => new { b.StartDate, b.EndDate }).ToListAsync(ct);
        if (existing.FirstOrDefault(b => ScraBenefitRules.Overlap((b.StartDate, b.EndDate), (start, end))) is { } clash)
            throw new ValidationException($"This loan already has a benefit from {clash.StartDate:yyyy-MM-dd}{(clash.EndDate is { } ce ? $" to {ce:yyyy-MM-dd}" : " with no end date")} that overlaps these dates. End or cancel it first.");

        db.LoanScraBenefits.Add(new LoanScraBenefit { LoanId = loanId, StartDate = start, EndDate = end, RequestedDate = requested, Note = text });
        await EntityEditing.SaveAsync(db, ct);

        var charged = await db.LoanLateFees.AsNoTracking().Where(f => f.LoanId == loanId && f.InstallmentDueDate >= start && (end == null || f.InstallmentDueDate <= end))
            .Select(f => f.FeeAmount - f.WaivedAmount).ToListAsync(ct);
        return new ScraFeesToReview(charged.Count(a => a > 0m), charged.Where(a => a > 0m).Sum());
    }

    /// <summary>Sets the end date of a benefit still in effect. Needs End Date = U.</summary>
    public async Task EndAsync(int benefitId, byte[] rowVersion, DateOnly end, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanScraBenefit), nameof(LoanScraBenefit.EndDate))) throw new FieldPermissionException(["end SCRA benefits (Loan Scra Benefit › End Date)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var benefit = await db.LoanScraBenefits.SingleOrDefaultAsync(b => b.LoanScraBenefitId == benefitId, ct) ?? throw new ValidationException("This benefit is no longer on file.");
        if (benefit.IsCancelled) throw new ValidationException("This benefit was cancelled.");
        if (end < benefit.StartDate) throw new ValidationException($"The end date can't be before the start date ({benefit.StartDate:yyyy-MM-dd}).");
        var others = await db.LoanScraBenefits.AsNoTracking().Where(b => b.LoanId == benefit.LoanId && !b.IsCancelled && b.LoanScraBenefitId != benefitId)
            .Select(b => new { b.StartDate, b.EndDate }).ToListAsync(ct);
        if (others.Any(b => ScraBenefitRules.Overlap((b.StartDate, b.EndDate), (benefit.StartDate, end))))
            throw new ValidationException("That end date would overlap another benefit on this loan.");
        db.Entry(benefit).Property(b => b.RowVersion).OriginalValue = rowVersion;
        benefit.EndDate = end;
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Cancels a benefit entered by mistake, with a reason: it then counts for nothing. Needs Is Cancelled = U.</summary>
    public async Task CancelAsync(int benefitId, byte[] rowVersion, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanScraBenefit), nameof(LoanScraBenefit.IsCancelled)) || !set.CanUpdate(nameof(LoanScraBenefit), nameof(LoanScraBenefit.CancelReason)))
            throw new FieldPermissionException(["cancel SCRA benefits (Loan Scra Benefit › Is Cancelled and Cancel Reason)"]);
        var text = reason?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter the reason for cancelling the benefit.");
        if (text.Length > MaxReasonLength) throw new ValidationException($"The reason can be at most {MaxReasonLength} characters.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var benefit = await db.LoanScraBenefits.SingleOrDefaultAsync(b => b.LoanScraBenefitId == benefitId, ct) ?? throw new ValidationException("This benefit is no longer on file.");
        if (benefit.IsCancelled) throw new ValidationException("This benefit was already cancelled.");
        db.Entry(benefit).Property(b => b.RowVersion).OriginalValue = rowVersion;
        (benefit.IsCancelled, benefit.CancelReason) = (true, text);
        await EntityEditing.SaveAsync(db, ct);
    }
}
