using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Billing;

public sealed record BillTemplateSummary(string TemplateCode, TemplateUse Use, string? Description, string? PdfFileName, int Version, bool IsActive,
    IReadOnlyList<string> Fields, IReadOnlyList<string> LenderCodes, byte[] RowVersion);

/// <summary>What a template is for: the monthly bill (bill channel), the Loan Repayment Disclosure (letter channel, Q-89) or a late-schedule letter (late letter channel, 2026-11-18).</summary>
public enum TemplateUse { Bill, RepaymentDisclosure, LateLetter }

/// <summary>What an uploaded template was checked for: unknown field names refuse it; missing optional ones are just listed.</summary>
public sealed record TemplateCheck(IReadOnlyList<string> Unknown, IReadOnlyList<string> MissingRequired, IReadOnlyList<string> MissingOptional, int Pages)
{
    public bool Ok => Unknown.Count == 0 && MissingRequired.Count == 0 && Pages >= 1;
}

/// <summary>
/// Bill templates (Q-97): hot-fielded PDFs on the bill channel of the Correspondence Templates page. On upload the field names
/// are read and checked against <see cref="BillRules.TemplateFields"/>, so a typo is caught before 500 bills come out blank.
/// </summary>
public class BillTemplateService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances)
{
    public static string ChannelFor(TemplateUse use) => use switch
    {
        TemplateUse.Bill => CorrespondenceChannels.Bill,
        TemplateUse.LateLetter => CorrespondenceChannels.LateLetter,
        _ => CorrespondenceChannels.Letter,
    };

    private static TemplateUse UseFor(string channel) => channel switch
    {
        CorrespondenceChannels.Bill => TemplateUse.Bill,
        CorrespondenceChannels.LateLetter => TemplateUse.LateLetter,
        _ => TemplateUse.RepaymentDisclosure,
    };

    private static bool IsPdfChannel(string channel) => channel is CorrespondenceChannels.Bill or CorrespondenceChannels.Letter or CorrespondenceChannels.LateLetter;

    public static TemplateCheck Check(byte[] pdf, TemplateUse use = TemplateUse.Bill)
    {
        var (allowed, required) = use switch
        {
            TemplateUse.Bill => (BillRules.TemplateFields, BillRules.RequiredTemplateFields),
            TemplateUse.LateLetter => (LateNoticeRules.TemplateFields, LateNoticeRules.RequiredFields),
            _ => (DisclosureRules.TemplateFields, DisclosureRules.RequiredTemplateFields),
        };
        var names = BillPdf.FieldNames(pdf);
        var unknown = names.Where(n => !allowed.Contains(n)).OrderBy(n => n).ToList();
        var missingRequired = required.Where(f => !names.Contains(f)).ToList();
        var missingOptional = allowed.Where(f => !names.Contains(f) && !required.Contains(f)).OrderBy(n => n).ToList();
        return new TemplateCheck(unknown, missingRequired, missingOptional, BillPdf.PageCount(pdf));
    }

    public async Task<List<BillTemplateSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var templates = await db.CorrespondenceTemplates.AsNoTracking().Where(t => t.Channel == CorrespondenceChannels.Bill || t.Channel == CorrespondenceChannels.Letter
            || t.Channel == CorrespondenceChannels.LateLetter).OrderBy(t => t.TemplateCode).ToListAsync(ct);
        var lenders = await db.Lenders.AsNoTracking().Select(l => new { l.BillTemplateCode, l.LenderCode }).ToListAsync(ct);
        // A disclosure template belongs to loan programs (2026-11-17); "Used by" lists them as LENDER/PROGRAM.
        var programs = await db.LoanPrograms.AsNoTracking().Where(p => p.DisclosureTemplateCode != null)
            .Select(p => new { p.DisclosureTemplateCode, p.LoanTypeCode, p.Lender.LenderCode }).ToListAsync(ct);
        var lateSteps = await db.LoanProgramDelinquencySteps.AsNoTracking().Where(s => s.TemplateCode != null)
            .Select(s => new { s.TemplateCode, s.LoanTypeCode, s.Program.Lender.LenderCode }).ToListAsync(ct); // a late letter belongs to late-schedule steps
        return templates.Select(t => new BillTemplateSummary(t.TemplateCode, UseFor(t.Channel), t.Description, t.PdfFileName, t.Version, t.IsActive,
            t.PdfTemplate is { Length: > 0 } pdf ? BillPdf.FieldNames(pdf) : [],
            lenders.Where(l => l.BillTemplateCode == t.TemplateCode).Select(l => l.LenderCode)
                .Concat(programs.Where(p => p.DisclosureTemplateCode == t.TemplateCode).Select(p => $"{p.LenderCode}/{p.LoanTypeCode}"))
                .Concat(lateSteps.Where(s => s.TemplateCode == t.TemplateCode).Select(s => $"{s.LenderCode}/{s.LoanTypeCode}").Distinct()).ToList(), t.RowVersion)).ToList();
    }

    public async Task<byte[]?> PdfAsync(string templateCode, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.CorrespondenceTemplates.Where(t => t.TemplateCode == templateCode).Select(t => t.PdfTemplate).SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Adds a bill template, or replaces an existing one's PDF (its version goes up by 1; bills already made keep the PDF they
    /// were made from). Refused if the PDF has field names a bill doesn't fill, or lacks the required ones.
    /// </summary>
    public async Task<TemplateCheck> UploadAsync(string templateCode, string? description, string fileName, byte[] pdf, CancellationToken ct = default)
        => await UploadAsync(templateCode, description, fileName, pdf, TemplateUse.Bill, ct);

    public async Task<TemplateCheck> UploadAsync(string templateCode, string? description, string fileName, byte[] pdf, TemplateUse use, CancellationToken ct = default)
    {
        templateCode = templateCode.Trim().ToUpperInvariant();
        var problems = new List<string>();
        if (templateCode.Length is 0 or > 20 || !templateCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            problems.Add("Template code must be 1 to 20 letters, digits, - or _.");
        if (description?.Trim().Length > 200) problems.Add("Description can be at most 200 characters.");
        if (fileName.Length > 200) fileName = fileName[^200..];
        EntityEditing.ThrowIfAny(problems);

        TemplateCheck check;
        try { check = Check(pdf, use); }
        catch (ArgumentException ex) { throw new ValidationException(ex.Message); }
        if (check.Unknown.Count > 0)
            problems.Add($"The PDF has fields {(use switch { TemplateUse.Bill => "a bill", TemplateUse.LateLetter => "a late letter", _ => "the disclosure" })} doesn't fill (check the spelling): " + string.Join(", ", check.Unknown) + ".");
        if (check.MissingRequired.Count > 0)
            problems.Add("The PDF needs these fields: " + string.Join(", ", check.MissingRequired) + ".");
        EntityEditing.ThrowIfAny(problems);

        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var template = await db.CorrespondenceTemplates.SingleOrDefaultAsync(t => t.TemplateCode == templateCode, ct);
        if (template is null)
        {
            if (!set.CanCreate(nameof(CorrespondenceTemplate))) throw new FieldPermissionException(["add Correspondence Template records"]);
            template = new CorrespondenceTemplate { TemplateCode = templateCode, Channel = ChannelFor(use), Version = 1 };
            db.CorrespondenceTemplates.Add(template);
        }
        else
        {
            if (template.Channel != ChannelFor(use))
                throw new ValidationException($"Template {templateCode} is already used for something else. Pick another code.");
            template.Version++;
        }
        template.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        template.PdfTemplate = pdf;
        template.PdfFileName = Path.GetFileName(fileName);
        // The guard checks Update on the PDF, file name and description; the version follows from a new PDF.
        using (allowances.Allow(new FieldKey(nameof(CorrespondenceTemplate), nameof(CorrespondenceTemplate.Version))))
            await EntityEditing.SaveAsync(db, ct);
        return check;
    }

    public async Task SetActiveAsync(string templateCode, byte[] rowVersion, bool active, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var template = await db.CorrespondenceTemplates.SingleOrDefaultAsync(t => t.TemplateCode == templateCode
            && (t.Channel == CorrespondenceChannels.Bill || t.Channel == CorrespondenceChannels.Letter || t.Channel == CorrespondenceChannels.LateLetter), ct)
            ?? throw new ValidationException("This template isn't on file.");
        db.Entry(template).Property(t => t.RowVersion).OriginalValue = rowVersion;
        template.IsActive = active;
        await EntityEditing.SaveAsync(db, ct);
    }
}

/// <summary>The Bill Messages page (Q-97): messages printed in the bill's Account Messages box.</summary>
public class BillMessageService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<List<BillMessage>> ListAsync(int? lenderId, DateOnly? activeOn, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.BillMessages.AsNoTracking().Include(m => m.Lender).AsQueryable();
        if (lenderId is { } id) query = query.Where(m => m.LenderId == id);
        if (activeOn is { } day) query = query.Where(m => m.StartDate <= day && (m.EndDate == null || m.EndDate >= day));
        return await query.OrderBy(m => m.Lender.LenderCode).ThenByDescending(m => m.StartDate).ToListAsync(ct);
    }

    /// <summary>Adds the message when its id is 0. Returns the id.</summary>
    public async Task<int> SaveAsync(BillMessage edited, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.BillMessageId == 0;
        var message = isNew ? new BillMessage() : await db.BillMessages.SingleOrDefaultAsync(m => m.BillMessageId == edited.BillMessageId, ct)
            ?? throw new ValidationException("This message has been deleted.");
        var entry = isNew ? db.BillMessages.Add(message) : db.Entry(message);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (!await db.Lenders.AnyAsync(l => l.LenderId == message.LenderId, ct)) problems.Add("Choose a lender.");
        else if (message.LoanTypeCode is { } program && !await db.LoanPrograms.AnyAsync(p => p.LoanTypeCode == program && p.LenderId == message.LenderId, ct))
            problems.Add($"Program {program} doesn't belong to that lender.");
        if (message.Title.Length == 0) problems.Add("Enter a title.");
        if (message.Body.Length == 0) problems.Add("Enter the message.");
        if (message.StartDate == default) problems.Add("Enter the first date it's printed.");
        if (message.EndDate < message.StartDate) problems.Add("The end date can't be before the start date.");
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);
        await EntityEditing.SaveAsync(db, ct);
        return message.BillMessageId;
    }

    public async Task DeleteAsync(int messageId, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var message = await db.BillMessages.SingleOrDefaultAsync(m => m.BillMessageId == messageId, ct);
        if (message is null) return;
        if (await db.BillingStatements.AnyAsync(b => b.BillMessageId == messageId, ct))
            throw new ValidationException("This message has been printed on bills, so it's kept for the record. Give it an end date instead.");
        db.Entry(message).Property(m => m.RowVersion).OriginalValue = rowVersion;
        db.BillMessages.Remove(message);
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Messages for the same lender and program whose dates overlap: only one of them prints on a bill.</summary>
    public static List<string> Overlaps(IReadOnlyList<BillMessage> messages) =>
        messages.SelectMany((a, i) => messages.Skip(i + 1).Where(b => a.LenderId == b.LenderId && a.LoanTypeCode == b.LoanTypeCode
                && a.StartDate <= (b.EndDate ?? DateOnly.MaxValue) && b.StartDate <= (a.EndDate ?? DateOnly.MaxValue))
            .Select(b => $"\"{a.Title}\" and \"{b.Title}\" overlap for {a.Lender?.LenderCode}{(a.LoanTypeCode is null ? "" : " " + a.LoanTypeCode)}: only the newer one prints."))
            .ToList();
}
