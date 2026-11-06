using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

public sealed record LenderSummary(int LenderId, string LenderCode, string LenderName, string? City, string? StateProvince, int ProgramCount);

/// <summary>What to do with the lender's ACH account number on save. It's never sent back to a page.</summary>
public sealed record AchAccountChange(bool Clear, string? NewNumber)
{
    public static readonly AchAccountChange None = new(false, null);
}

/// <summary>The Lenders page (docs/05-website-pages.md).</summary>
public class LenderService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector)
{
    public async Task<List<LenderSummary>> SearchAsync(string? text, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Lenders.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();
            query = query.Where(l => l.LenderCode.Contains(text) || l.LenderName.Contains(text));
        }
        return await query.OrderBy(l => l.LenderCode)
            .Select(l => new LenderSummary(l.LenderId, l.LenderCode, l.LenderName, l.City, l.StateProvince, l.Programs.Count))
            .ToListAsync(ct);
    }

    public async Task<Lender?> GetAsync(int lenderId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().SingleOrDefaultAsync(l => l.LenderId == lenderId, ct);
    }

    /// <summary>"•••• 6789", or null when none is on file.</summary>
    public string? MaskedAchAccountNumber(Lender lender) =>
        lender.AchAccountNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null;

    public async Task<bool> HasReportingProgramsAsync(int lenderId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanPrograms.AnyAsync(p => p.LenderId == lenderId && p.ReportToCreditBureaus, ct);
    }

    /// <summary>Adds the lender when its id is 0. Returns the id.</summary>
    public async Task<int> SaveAsync(Lender edited, AchAccountChange ach, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.LenderId == 0;

        var lender = isNew ? new Lender() : await db.Lenders.SingleOrDefaultAsync(l => l.LenderId == edited.LenderId, ct)
            ?? throw new ValidationException("This lender has been deleted.");
        var entry = isNew ? db.Lenders.Add(lender) : db.Entry(lender);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (ach.Clear) lender.AchAccountNumber = null;
        else if (ach.NewNumber is { } number)
        {
            number = number.Trim();
            if (BankNumbers.IsValidAccountNumber(number)) lender.AchAccountNumber = protector.Protect(number);
            else problems.Add("ACH account number must be 4 to 17 digits.");
        }

        await ValidateAsync(db, lender, problems, ct);
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        await EntityEditing.SaveAsync(db, ct);
        return lender.LenderId;
    }

    private static async Task ValidateAsync(SlsDbContext db, Lender l, List<string> problems, CancellationToken ct)
    {
        if (l.LenderCode.Length == 0) problems.Add("Enter a lender code.");
        // Letters, digits, - and _ only: the code is part of the file names written to the print folders (security check, 2026-11-06).
        else if (!l.LenderCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) problems.Add("Lender code can only have letters, digits, - and _ (no spaces).");
        else if (await db.Lenders.AnyAsync(o => o.LenderCode == l.LenderCode && o.LenderId != l.LenderId, ct))
            problems.Add($"Lender code {l.LenderCode} is already used.");
        if (l.LenderName.Length == 0) problems.Add("Enter the lender's name.");

        if (l.CountryCode.Length != 2 || !l.CountryCode.All(char.IsAsciiLetterUpper))
            problems.Add("Country code must be 2 capital letters, e.g. US.");
        if (l.AchRoutingNumber is not null && !BankNumbers.IsValidRoutingNumber(l.AchRoutingNumber))
            problems.Add("ACH routing number isn't a valid 9-digit ABA routing number.");
        if (l.AchRateDiscount < 0) problems.Add("ACH rate discount can't be negative.");

        if (l.Metro2ReporterPhone is { } phone && (phone.Length != 10 || !phone.All(char.IsAsciiDigit)))
            problems.Add("Metro 2 reporter phone must be 10 digits, with no spaces or punctuation.");
        if (l.Metro2ProgramRevisionDate < l.Metro2ProgramDate)
            problems.Add("Metro 2 program revision date can't be before the program date.");
        problems.AddRange(NachaRules.Normalize(l));

        // Q-97: what bills print about the lender.
        if (l.PaymentCountryCode.Length != 2 || !l.PaymentCountryCode.All(char.IsAsciiLetterUpper))
            problems.Add("Payment address country code must be 2 capital letters, e.g. US.");
        var anyPaymentLine = new[] { l.PaymentAddressLine2, l.PaymentAddressLine3, l.PaymentCity, l.PaymentStateProvince, l.PaymentPostalCode }.Any(x => x is not null);
        if (l.PaymentAddressLine1 is null && anyPaymentLine) problems.Add("Enter line 1 of the payment mailing address.");
        if (l.PaymentAddressLine1 is not null && l.PaymentCity is null) problems.Add("Enter the payment mailing address's city.");
        if (l.Website is { } site && !(Uri.TryCreate(site, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            problems.Add("Website must be a full https:// address, e.g. https://www.example.org.");
        if (l.BillTemplateCode is { } template
            && !await db.CorrespondenceTemplates.AnyAsync(t => t.TemplateCode == template && t.Channel == CorrespondenceChannels.Bill, ct))
            problems.Add($"There's no bill template {template}. Upload it on the Bill and Letter Templates page first.");
        if (l.DisclosureTemplateCode is { } disclosure
            && !await db.CorrespondenceTemplates.AnyAsync(t => t.TemplateCode == disclosure && t.Channel == CorrespondenceChannels.Letter, ct))
            problems.Add($"There's no repayment disclosure template {disclosure}. Upload it on the Bill and Letter Templates page first.");

        if (l.LenderId != 0 && await db.LoanPrograms.AnyAsync(p => p.LenderId == l.LenderId && p.ReportToCreditBureaus, ct)
            && Metro2Rules.MissingLenderFields(l) is { Count: > 0 } missing)
            problems.Add("This lender has programs that report to the credit bureaus, so it needs: " + string.Join(", ", missing) + ".");
    }

    public async Task DeleteAsync(int lenderId, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var lender = await db.Lenders.SingleOrDefaultAsync(l => l.LenderId == lenderId, ct);
        if (lender is null) return;
        if (await db.LoanPrograms.AnyAsync(p => p.LenderId == lenderId, ct) || await db.Loans.AnyAsync(l => l.LenderId == lenderId, ct))
            throw new ValidationException("This lender has loan programs or loans, so it can't be deleted.");

        db.Entry(lender).Property(l => l.RowVersion).OriginalValue = rowVersion;
        db.Lenders.Remove(lender);
        await EntityEditing.SaveAsync(db, ct);
    }
}
