using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

/// <param name="RateToday">The fixed rate, or the schedule's rate today; null if there's none.</param>
public sealed record ProgramSummary(
    string LoanTypeCode, string LoanProgramName, string LenderCode, string RateType, decimal? RateToday, string LateFeeType,
    bool ReportToCreditBureaus, int StepCount);

/// <summary>The rate schedule entry in effect on <paramref name="Today"/>, if any.</summary>
public sealed record ScheduleRateToday(DateOnly Today, decimal? Rate, DateOnly? Since, DateOnly? Until);

public sealed record LenderOption(int LenderId, string LenderCode, string LenderName);

public sealed record RateScheduleOption(Guid VariableRateScheduleId, string Label);

public sealed record TemplateOption(string TemplateCode, string Channel, string? Description, bool IsActive);

public sealed record PaymentCodeOption(string ApplicationCode, string Description);

/// <summary>The Loan Programs page, including its late schedule sub-grid (docs/05-website-pages.md).</summary>
public class LoanProgramService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, BusinessClock business)
{
    public async Task<List<ProgramSummary>> SearchAsync(string? text, CancellationToken ct = default)
    {
        var today = business.Today;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.LoanPrograms.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();
            query = query.Where(p => p.LoanTypeCode.Contains(text) || p.LoanProgramName.Contains(text));
        }
        return await query.OrderBy(p => p.LoanTypeCode)
            .Select(p => new ProgramSummary(p.LoanTypeCode, p.LoanProgramName, p.Lender.LenderCode, p.RateType,
                p.RateType == RateTypes.Fixed
                    ? p.FixedInterestRate
                    : p.VariableRateSchedule!.Entries.Where(e => e.StartDate <= today && (e.EndDate == null || e.EndDate >= today))
                        .Select(e => (decimal?)e.Rate).FirstOrDefault(),
                p.LateFeeType, p.ReportToCreditBureaus, p.DelinquencySteps.Count))
            .ToListAsync(ct);
    }

    /// <summary>What a variable-rate loan loaded today would start at.</summary>
    public async Task<ScheduleRateToday> RateTodayAsync(Guid scheduleId, CancellationToken ct = default)
    {
        var today = business.Today;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entry = await db.VariableRateEntries.AsNoTracking()
            .Where(e => e.VariableRateScheduleId == scheduleId && e.StartDate <= today && (e.EndDate == null || e.EndDate >= today))
            .FirstOrDefaultAsync(ct);
        return new ScheduleRateToday(today, entry?.Rate, entry?.StartDate, entry?.EndDate);
    }

    /// <summary>The program with its late schedule, in days-late order.</summary>
    public async Task<LoanProgram?> GetAsync(string loanTypeCode, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var program = await db.LoanPrograms.AsNoTracking().Include(p => p.DelinquencySteps)
            .SingleOrDefaultAsync(p => p.LoanTypeCode == loanTypeCode, ct);
        program?.DelinquencySteps.Sort((a, b) => (a.DaysLate, a.ActionCode).CompareTo((b.DaysLate, b.ActionCode)));
        return program;
    }

    public async Task<List<LenderOption>> ListLendersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode)
            .Select(l => new LenderOption(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    public async Task<List<RateScheduleOption>> ListRateSchedulesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.VariableRateSchedules.AsNoTracking().OrderBy(s => s.Label)
            .Select(s => new RateScheduleOption(s.VariableRateScheduleId, s.Label)).ToListAsync(ct);
    }

    /// <summary>The active payment codes marked Forgiveness: what a program can post its forgiveness with (R-120).</summary>
    public async Task<List<PaymentCodeOption>> ListForgivenessCodesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PaymentApplicationCodes.AsNoTracking().Where(c => c.IsForgiveness && c.IsActive).OrderBy(c => c.ApplicationCode)
            .Select(c => new PaymentCodeOption(c.ApplicationCode, c.Description)).ToListAsync(ct);
    }

    public async Task<List<TemplateOption>> ListTemplatesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.CorrespondenceTemplates.AsNoTracking().OrderBy(t => t.TemplateCode)
            .Select(t => new TemplateOption(t.TemplateCode, t.Channel, t.Description, t.IsActive)).ToListAsync(ct);
    }

    /// <summary>Saves the program's own fields; steps are saved one at a time with <see cref="SaveStepAsync"/>.</summary>
    public async Task SaveAsync(LoanProgram edited, bool isNew, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        if (isNew && await db.LoanPrograms.AnyAsync(p => p.LoanTypeCode == edited.LoanTypeCode.Trim(), ct))
            throw new ValidationException($"Loan type code {edited.LoanTypeCode.Trim()} is already used.");
        var program = isNew ? new LoanProgram() : await db.LoanPrograms.SingleOrDefaultAsync(p => p.LoanTypeCode == edited.LoanTypeCode, ct)
            ?? throw new ValidationException("This loan program has been deleted.");
        var entry = isNew ? db.LoanPrograms.Add(program) : db.Entry(program);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        await ValidateAsync(db, program, problems, ct);
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);
        await EntityEditing.SaveAsync(db, ct);
    }

    private static async Task ValidateAsync(SlsDbContext db, LoanProgram p, List<string> problems, CancellationToken ct)
    {
        if (p.LoanTypeCode.Length == 0) problems.Add("Enter a loan type code.");
        else if (p.LoanTypeCode.Any(char.IsWhiteSpace)) problems.Add("Loan type code can't contain spaces.");
        if (p.LoanProgramName.Length == 0) problems.Add("Enter the program name.");

        var lender = await db.Lenders.AsNoTracking().SingleOrDefaultAsync(l => l.LenderId == p.LenderId, ct);
        if (lender is null) problems.Add("Choose the lender that owns this program.");

        if (p.MinimumPaymentAmount < 0) problems.Add("Minimum payment amount can't be negative.");
        if (p.MaximumRepaymentTermMonths <= 0) problems.Add("Maximum repayment term must be at least 1 month.");
        if (p.DaysToFirstPayment < 0) problems.Add("Days to first payment can't be negative.");
        if (p.AchDebitDaysBeforeDue > NachaRules.MaximumDebitDaysBeforeDue)
            problems.Add($"ACH debit days before the due date can be at most {NachaRules.MaximumDebitDaysBeforeDue}.");
        if (p.BillDaysBeforeDue is < BillRules.MinBillDaysBeforeDue or > BillRules.MaxBillDaysBeforeDue)
            problems.Add($"Bill days before the due date must be from {BillRules.MinBillDaysBeforeDue} to {BillRules.MaxBillDaysBeforeDue}.");
        if (p.DisclosureTemplateCode is { } disclosure
            && !await db.CorrespondenceTemplates.AnyAsync(t => t.TemplateCode == disclosure && t.Channel == CorrespondenceChannels.Letter, ct))
            problems.Add($"There's no repayment disclosure template {disclosure}. Upload it on the Bill and Letter Templates page first.");
        if (p.RepaymentNoticeEmailTemplateCode is { } notice
            && !await db.CorrespondenceTemplates.AnyAsync(t => t.TemplateCode == notice && t.Channel == CorrespondenceChannels.Email, ct))
            problems.Add($"There's no email template {notice}. Add it on the Email Templates page first.");
        switch (p.RateType)
        {
            case RateTypes.Fixed:
                if (p.FixedInterestRate is not { } rate) problems.Add("Enter the program's fixed interest rate.");
                else if (rate is < 0 or >= 100) problems.Add("Fixed interest rate must be from 0 to less than 100%.");
                else if (rate == 0 && !p.ZeroRateAllowed) problems.Add("A 0% fixed rate needs \"Zero rate allowed\" ticked.");
                if (p.VariableRateScheduleId is not null) problems.Add("A fixed-rate program doesn't use a rate schedule.");
                break;
            case RateTypes.Variable:
                if (p.VariableRateScheduleId is not { } scheduleId) problems.Add("Choose the program's variable rate schedule.");
                else if (!await db.VariableRateSchedules.AnyAsync(s => s.VariableRateScheduleId == scheduleId, ct))
                    problems.Add("That rate schedule has been deleted. Choose another.");
                if (p.FixedInterestRate is not null) problems.Add("A variable-rate program doesn't have a fixed rate.");
                break;
            default:
                problems.Add("Choose fixed or variable rate.");
                break;
        }
        if (p.OnTimePaymentPercent is <= 0 or > 100) problems.Add("On-time payment percent must be more than 0 and at most 100.");

        // Forgiveness (R-117) and the refund settings (R-103c): fixed lists, so a bad value can't be saved.
        if (!ForgivenessMethods.All.Contains(p.ForgivenessMethod)) problems.Add("Choose how this program forgives loans.");
        if (string.IsNullOrWhiteSpace(p.ForgivenessPaymentCode)) p.ForgivenessPaymentCode = null; // the page's "Not set"
        if (p.ForgivenessPaymentCode is { } forgivenessCode)
        {
            if (!await db.PaymentApplicationCodes.AnyAsync(c => c.ApplicationCode == forgivenessCode && c.IsForgiveness && c.IsActive))
                problems.Add("Choose an active payment code that is marked Forgiveness.");
        }
        else if (p.ForgivenessMethod != ForgivenessMethods.None)
            problems.Add("Choose the payment code this program's forgiveness is posted with (a code marked Forgiveness, on the Payment Codes page).");
        if (string.IsNullOrWhiteSpace(p.RefundBasis)) p.RefundBasis = null; // the page's "Not set"
        if (p.RefundBasis is { } refundBasis && !RefundBases.All.Contains(refundBasis)) problems.Add("Choose what is refunded: all payments, or only the part forgiven.");

        // Deferment (R-76, R-81): a program loads into at most one type, and only one of the types it allows.
        if (p.DefaultDefermentMonths is < 0 or > 240) problems.Add("Default deferment length must be from 0 to 240 months.");
        if (p.LoadsIntoDefermentTypeCode is { } loadsInto && !await db.LoanProgramDefermentTypes.AnyAsync(a => a.LoanTypeCode == p.LoanTypeCode && a.DefermentTypeCode == loadsInto, ct))
            problems.Add($"Loans can only start in a deferment type the program allows. Allow {loadsInto} for this program first, or choose none.");

        switch (p.LateFeeType)
        {
            case LateFeeTypes.None:
                if (p.LateFeeValue != 0 || p.LateFeeMinimum is not null || p.LateFeeMaximum is not null || p.LateFeeLifetimeMaximum is not null)
                    problems.Add("With no late fee, leave the late fee amount at 0 and the minimum, maximum and lifetime maximum blank.");
                break;
            case LateFeeTypes.Fixed:
                if (p.LateFeeValue <= 0) problems.Add("Enter the late fee in dollars.");
                break;
            case LateFeeTypes.Percent:
                if (p.LateFeeValue is <= 0 or > 100) problems.Add("Enter the late fee percent: more than 0 and at most 100.");
                break;
            default:
                problems.Add("Choose a late fee type.");
                break;
        }
        if (p.LateFeeMinimum < 0 || p.LateFeeMaximum < 0) problems.Add("Late fee minimum and maximum can't be negative.");
        if (p.LateFeeMaximum < p.LateFeeMinimum) problems.Add("Late fee maximum can't be less than the minimum.");
        if (p.LateFeeLifetimeMaximum < 0) problems.Add("Late fee lifetime maximum can't be negative.");
        if (p.LateFeeLifetimeMaximum < p.LateFeeMaximum) problems.Add("Late fee lifetime maximum can't be less than the maximum fee.");
        // Returned payment and skip tracing fees (Q-137, Q-139): off by default; an amount is needed when on, and a maximum can't be below it.
        if (p.ReturnedPaymentFeeAmount < 0 || p.SkipTraceFeeAmount < 0) problems.Add("Returned payment and skip tracing fee amounts can't be negative.");
        if (p.ReturnedPaymentFeeEnabled && p.ReturnedPaymentFeeAmount <= 0) problems.Add("Enter the returned payment fee in dollars, or untick it.");
        if (p.SkipTraceFeeEnabled && p.SkipTraceFeeAmount <= 0) problems.Add("Enter the skip tracing fee in dollars, or untick it.");
        if (p.ReturnedPaymentFeeMaximum < 0 || p.SkipTraceFeeMaximum < 0) problems.Add("Returned payment and skip tracing fee maximums can't be negative.");
        if (p.ReturnedPaymentFeeMaximum < p.ReturnedPaymentFeeAmount) problems.Add("The returned payment fee maximum can't be less than the fee.");
        if (p.SkipTraceFeeMaximum < p.SkipTraceFeeAmount) problems.Add("The skip tracing fee maximum can't be less than the fee.");
        if (p.MinimumPastDueAmount < 0) problems.Add("Minimum past due amount can't be negative.");
        else if (decimal.Round(p.MinimumPastDueAmount, 2) != p.MinimumPastDueAmount) problems.Add("Minimum past due amount can have at most 2 decimal places.");

        if (p.Metro2PortfolioType is { } portfolio && !Metro2Rules.PortfolioTypes.Contains(portfolio))
            problems.Add("Metro 2 portfolio type must be C, I, M, O or R.");
        if (p.Metro2AccountType is { } account && (account.Length != 2 || !account.All(char.IsAsciiLetterOrDigit)))
            problems.Add("Metro 2 account type must be 2 characters, e.g. 12 for an education loan.");
        if (p.ReportToCreditBureaus)
        {
            if (p.Metro2PortfolioType is null || p.Metro2AccountType is null)
                problems.Add("A program that reports to the credit bureaus needs a Metro 2 portfolio type and account type.");
            if (lender is not null && Metro2Rules.MissingLenderFields(lender) is { Count: > 0 } missing)
                problems.Add($"Lender {lender.LenderCode} isn't set up for credit reporting yet. On the Lenders page, fill in: "
                    + string.Join(", ", missing) + ".");
        }
    }

    /// <summary>Deletes the program and its late schedule. Refused once loans use it.</summary>
    public async Task DeleteAsync(string loanTypeCode, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var program = await db.LoanPrograms.Include(p => p.DelinquencySteps).Include(p => p.AllowedDefermentTypes).SingleOrDefaultAsync(p => p.LoanTypeCode == loanTypeCode, ct);
        if (program is null) return;
        if (await db.Loans.AnyAsync(l => l.LoanTypeCode == loanTypeCode, ct))
            throw new ValidationException("Loans use this program, so it can't be deleted.");

        db.Entry(program).Property(p => p.RowVersion).OriginalValue = rowVersion;
        db.LoanProgramDelinquencySteps.RemoveRange(program.DelinquencySteps);
        db.LoanProgramDefermentTypes.RemoveRange(program.AllowedDefermentTypes);
        db.LoanPrograms.Remove(program);
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>The deferment types that can be chosen (active ones), for the program's allowed list.</summary>
    public async Task<List<DefermentType>> ListDefermentTypesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.DefermentTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.DefermentTypeCode).ToListAsync(ct);
    }

    /// <summary>The deferment types the program allows (R-81).</summary>
    public async Task<List<string>> ListAllowedDefermentTypesAsync(string loanTypeCode, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanProgramDefermentTypes.AsNoTracking().Where(a => a.LoanTypeCode == loanTypeCode)
            .OrderBy(a => a.DefermentTypeCode).Select(a => a.DefermentTypeCode).ToListAsync(ct);
    }

    /// <summary>
    /// Makes the program's allowed deferment types exactly <paramref name="codes"/>. Adding one needs Add new records on the allowed-type
    /// list; taking one off needs Delete records, and is refused for the type the program's new loans start in.
    /// </summary>
    public async Task SetAllowedDefermentTypesAsync(string loanTypeCode, IReadOnlyCollection<string> codes, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var program = await db.LoanPrograms.AsNoTracking().SingleOrDefaultAsync(p => p.LoanTypeCode == loanTypeCode, ct)
            ?? throw new ValidationException("This loan program has been deleted.");
        var wanted = codes.Distinct().ToHashSet();
        var current = await db.LoanProgramDefermentTypes.Where(a => a.LoanTypeCode == loanTypeCode).ToListAsync(ct);

        var adding = wanted.Except(current.Select(a => a.DefermentTypeCode)).ToList();
        var removing = current.Where(a => !wanted.Contains(a.DefermentTypeCode)).ToList();
        if (adding.Count > 0 && !set.CanCreate(nameof(LoanProgramDefermentType)))
            throw new FieldPermissionException(["add deferment types to a program"]);
        if (removing.Count > 0 && !set.CanDelete(nameof(LoanProgramDefermentType)))
            throw new FieldPermissionException(["take deferment types off a program"]);
        if (removing.Any(a => a.DefermentTypeCode == program.LoadsIntoDefermentTypeCode))
            throw new ValidationException($"New loans of this program start in {program.LoadsIntoDefermentTypeCode}. Change that to none (or another type) first.");
        foreach (var code in adding)
            if (!await db.DefermentTypes.AnyAsync(t => t.DefermentTypeCode == code && t.IsActive, ct))
                throw new ValidationException($"Deferment type {code} doesn't exist or isn't active.");

        db.LoanProgramDefermentTypes.RemoveRange(removing);
        db.LoanProgramDefermentTypes.AddRange(adding.Select(code => new LoanProgramDefermentType { LoanTypeCode = loanTypeCode, DefermentTypeCode = code }));
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Adds the step when its id is 0.</summary>
    public async Task SaveStepAsync(LoanProgramDelinquencyStep edited, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var isNew = edited.DelinquencyStepId == 0;

        var step = isNew ? new LoanProgramDelinquencyStep()
            : await db.LoanProgramDelinquencySteps.SingleOrDefaultAsync(s => s.DelinquencyStepId == edited.DelinquencyStepId, ct)
              ?? throw new ValidationException("This step has been deleted.");
        var entry = isNew ? db.LoanProgramDelinquencySteps.Add(step) : db.Entry(step);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (!await db.LoanPrograms.AnyAsync(p => p.LoanTypeCode == step.LoanTypeCode, ct)) problems.Add("Save the program first.");
        if (step.DaysLate <= 0) problems.Add("Days late must be at least 1.");
        if (!DelinquencyActionCodes.All.Contains(step.ActionCode)) problems.Add("Choose an action.");
        else if (await db.LoanProgramDelinquencySteps.AnyAsync(s => s.LoanTypeCode == step.LoanTypeCode && s.DaysLate == step.DaysLate
                     && s.ActionCode == step.ActionCode && s.DelinquencyStepId != step.DelinquencyStepId, ct))
            problems.Add($"There's already a {step.ActionCode} step at {step.DaysLate} days late.");

        var channel = TemplateChannel(step.ActionCode);
        if (step.TemplateCode is { } code)
        {
            var template = await db.CorrespondenceTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.TemplateCode == code, ct);
            if (channel is null) problems.Add($"A {step.ActionCode} step doesn't use a template. Leave it blank.");
            else if (template is null) problems.Add($"There's no template {code}.");
            else if (template.Channel != channel)
                problems.Add($"Template {code} is {Describe(template.Channel)}; a {step.ActionCode} step needs {Describe(channel)} template.");
        }

        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);
        await EntityEditing.SaveAsync(db, ct);
    }

    public async Task DeleteStepAsync(int stepId, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var step = await db.LoanProgramDelinquencySteps.SingleOrDefaultAsync(s => s.DelinquencyStepId == stepId, ct);
        if (step is null) return;
        db.Entry(step).Property(s => s.RowVersion).OriginalValue = rowVersion;
        db.LoanProgramDelinquencySteps.Remove(step);
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>The template channel an action uses: email for EMAIL, letter for LETTER, none otherwise.</summary>
    private static string Describe(string channel) => channel switch
    {
        CorrespondenceChannels.Email => "an email",
        CorrespondenceChannels.LateLetter => "a late letter",
        CorrespondenceChannels.Bill => "a bill",
        _ => "a repayment disclosure",
    };

    public static string? TemplateChannel(string actionCode) => actionCode switch
    {
        DelinquencyActionCodes.Email => CorrespondenceChannels.Email,
        DelinquencyActionCodes.Letter => CorrespondenceChannels.LateLetter, // a late-schedule letter has its own kind of template (2026-11-18)
        _ => null,
    };
}
