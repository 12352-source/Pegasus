using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Mail;

public sealed record EmailTemplateSummary(string TemplateCode, string? Description, string Subject, string Body, int Version, bool IsActive,
    IReadOnlyList<string> Programs, byte[] RowVersion);

/// <summary>
/// The Email Templates page: the plain-text emails that late-schedule <c>EMAIL</c> steps send (docs/02-data-model.md, "Late-schedule
/// emails and letters", Q-149). The subject and body use <c>{merge fields}</c>; unknown names are refused, and the email must print
/// the account number, loan number and role code.
/// </summary>
public class EmailTemplateService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances)
{
    public async Task<List<EmailTemplateSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var templates = await db.CorrespondenceTemplates.AsNoTracking().Where(t => t.Channel == CorrespondenceChannels.Email).OrderBy(t => t.TemplateCode).ToListAsync(ct);
        var steps = await db.LoanProgramDelinquencySteps.AsNoTracking().Where(s => s.TemplateCode != null)
            .Select(s => new { s.TemplateCode, s.LoanTypeCode, s.Program.Lender.LenderCode }).ToListAsync(ct);
        return templates.Select(t => new EmailTemplateSummary(t.TemplateCode, t.Description, t.Subject ?? "", t.Body ?? "", t.Version, t.IsActive,
            steps.Where(s => s.TemplateCode == t.TemplateCode).Select(s => $"{s.LenderCode}/{s.LoanTypeCode}").Distinct().OrderBy(s => s).ToList(), t.RowVersion)).ToList();
    }

    /// <summary>Adds the template, or changes the existing one with that code (its version goes up by 1 when the wording changes).</summary>
    public async Task SaveAsync(string templateCode, string? description, string subject, string body, byte[]? rowVersion, CancellationToken ct = default)
    {
        templateCode = templateCode.Trim().ToUpperInvariant();
        subject = subject.Trim();
        body = body.Trim();
        var problems = new List<string>();
        if (templateCode.Length is 0 or > 20 || !templateCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            problems.Add("Template code must be 1 to 20 letters, digits, - or _.");
        if (description?.Trim().Length > 200) problems.Add("Description can be at most 200 characters.");
        if (subject.Length == 0) problems.Add("Enter a subject.");
        else if (subject.Length > 200) problems.Add("Subject can be at most 200 characters.");
        if (body.Length == 0) problems.Add("Enter the email text.");
        if (subject.Length > 0 && body.Length > 0) problems.AddRange(LateNoticeRules.EmailProblems(subject, body));
        EntityEditing.ThrowIfAny(problems);

        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var template = await db.CorrespondenceTemplates.SingleOrDefaultAsync(t => t.TemplateCode == templateCode, ct);
        if (template is null)
        {
            if (!set.CanCreate(nameof(CorrespondenceTemplate))) throw new FieldPermissionException(["add Correspondence Template records"]);
            template = new CorrespondenceTemplate { TemplateCode = templateCode, Channel = CorrespondenceChannels.Email, Version = 1 };
            db.CorrespondenceTemplates.Add(template);
        }
        else
        {
            if (template.Channel != CorrespondenceChannels.Email)
                throw new ValidationException($"Template {templateCode} is already used for something else. Pick another code.");
            if (rowVersion is not null) db.Entry(template).Property(t => t.RowVersion).OriginalValue = rowVersion;
            if (template.Subject != subject || template.Body != body) template.Version++;
        }
        template.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        template.Subject = subject;
        template.Body = body;
        using (allowances.Allow(new FieldKey(nameof(CorrespondenceTemplate), nameof(CorrespondenceTemplate.Version))))
            await EntityEditing.SaveAsync(db, ct);
    }

    public async Task SetActiveAsync(string templateCode, byte[] rowVersion, bool active, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var template = await db.CorrespondenceTemplates.SingleOrDefaultAsync(t => t.TemplateCode == templateCode && t.Channel == CorrespondenceChannels.Email, ct)
            ?? throw new ValidationException("This template isn't on file.");
        db.Entry(template).Property(t => t.RowVersion).OriginalValue = rowVersion;
        template.IsActive = active;
        await EntityEditing.SaveAsync(db, ct);
    }
}
