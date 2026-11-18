using Microsoft.EntityFrameworkCore;
using Sls.Domain;

namespace Sls.Infrastructure;

/// <summary>
/// Sample reference data for development only: one lender, a fixed and a variable program
/// with late schedules, one rate schedule, one email template and an admin user. It is
/// never part of a migration, so it can't reach test or production. The sample data is skipped if a
/// lender exists; the second administrator is added whenever it's missing.
/// </summary>
public static class DevDataSeeder
{
    public const string LenderCode = "DEMO";

    /// <summary>
    /// A second administrator for development sign-in. Administrators can't change their own
    /// permissions, so a lone developer signs in as this account to grant their own. Entra ID
    /// sign-ins are email addresses, so they can never match this name.
    /// </summary>
    public const string SecondAdminLogin = @"DEV\second-admin";

    public const decimal DemoFixedRate = 5.125m;
    public static readonly Guid DemoScheduleId = Guid.Parse("6f1c2e4a-1b2c-4d5e-8f90-123456789abc");

    /// <summary>Returns true if anything was added.</summary>
    public static async Task<bool> SeedAsync(SlsDbContext db, string adminLogin, CancellationToken ct = default)
    {
        var added = false;
        if (!await db.AppUsers.AnyAsync(u => u.AdLogin == SecondAdminLogin, ct))
        {
            db.AppUsers.Add(new AppUser { AdLogin = SecondAdminLogin, DisplayName = "Second admin (development only)", IsAdmin = true });
            await db.SaveChangesAsync(ct);
            added = true;
        }

        // Sample programs seeded before programs had rates (Q-58) get them now, if still empty.
        foreach (var p in await db.LoanPrograms.Where(p => p.LoanTypeCode == "DEMOFIX" || p.LoanTypeCode == "DEMOVAR").ToListAsync(ct))
        {
            if (p.RateType == RateTypes.Fixed && p.FixedInterestRate is null) p.FixedInterestRate = DemoFixedRate;
            else if (p.RateType == RateTypes.Variable && p.VariableRateScheduleId is null
                     && await db.VariableRateSchedules.AnyAsync(s => s.VariableRateScheduleId == DemoScheduleId, ct))
                p.VariableRateScheduleId = DemoScheduleId;
        }
        // Sample payment application codes (Q-91), added once.
        if (!await db.PaymentApplicationCodes.AnyAsync(ct))
            db.PaymentApplicationCodes.AddRange(
                new PaymentApplicationCode { ApplicationCode = "PRIN", Description = "Extra payment to principal", ApplicationMethod = ApplicationMethods.PrincipalOnly, AdvancesDueDate = false },
                new PaymentApplicationCode { ApplicationCode = "INT", Description = "Interest only", ApplicationMethod = ApplicationMethods.InterestOnly, AdvancesDueDate = false },
                new PaymentApplicationCode { ApplicationCode = "FEE", Description = "Late fees only", ApplicationMethod = ApplicationMethods.LateFeeOnly, AdvancesDueDate = false });
        if (!await db.DefermentTypes.AnyAsync(ct)) // R-81: the starting list; in other environments administrators add them on the Deferment Types page
            db.DefermentTypes.AddRange(
                new DefermentType { DefermentTypeCode = "INSCHOOL", Description = "In school" },
                new DefermentType { DefermentTypeCode = "FORBEAR", Description = "Forbearance", RequiresSpecialPermission = true },
                new DefermentType { DefermentTypeCode = "MILITARY", Description = "Military service" },
                new DefermentType { DefermentTypeCode = "MEDICAL", Description = "Medical" },
                new DefermentType { DefermentTypeCode = "UNEMPLOY", Description = "Unemployment" });
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
            added = true;
        }

        if (await db.Lenders.AnyAsync(ct)) return added;

        db.AppUsers.Add(new AppUser { AdLogin = adminLogin, DisplayName = adminLogin, IsAdmin = true });

        db.CorrespondenceTemplates.Add(new CorrespondenceTemplate
        {
            TemplateCode = "LATE-EMAIL-1",
            Channel = CorrespondenceChannels.Email,
            Description = "First late notice (email)",
            Subject = "Your payment is past due",
            Body = "Dear {FirstName},\n\nYour payment of {ScheduledPayment} was due {NextPaymentDueDate}.\n\n"
                 + "Account {AccountNumber} {RoleCode} / Loan {LoanNumber}\n\nPlease call {BorrowerCallCenterPhone}.",
        });

        var lender = new Lender
        {
            LenderCode = LenderCode,
            LenderName = "Demo Lender (development only)",
            CountryCode = "US",
            AddressLine1 = "100 Example St",
            City = "Austin",
            StateProvince = "TX",
            PostalCode = "78701",
            StaffContactPhone = "+15125550100",
            BorrowerCallCenterPhone = "+18005550100",
            AchRateDiscount = 0.25m,
        };
        db.Lenders.Add(lender);

        var schedule = new VariableRateSchedule
        {
            VariableRateScheduleId = DemoScheduleId,
            Label = "Demo variable rate",
            Entries =
            [
                new() { StartDate = new(2026, 1, 1), EndDate = new(2026, 6, 30), Rate = 5.0m },
                new() { StartDate = new(2026, 7, 1), Rate = 5.125m },
            ],
        };
        db.VariableRateSchedules.Add(schedule);

        var fixedProgram = Program("DEMOFIX", "Demo fixed-rate scholarship loan", RateTypes.Fixed, lender);
        fixedProgram.FixedInterestRate = DemoFixedRate;
        var variableProgram = Program("DEMOVAR", "Demo variable-rate scholarship loan", RateTypes.Variable, lender);
        variableProgram.VariableRateSchedule = schedule;
        db.LoanPrograms.AddRange(fixedProgram, variableProgram);

        await db.SaveChangesAsync(ct);
        return true;
    }

    private static LoanProgram Program(string code, string name, string rateType, Lender lender) => new()
    {
        LoanTypeCode = code,
        LoanProgramName = name,
        Lender = lender,
        MinimumPaymentAmount = 50m,
        MaximumRepaymentTermMonths = 120,
        RateType = rateType,
        ZeroRateAllowed = false,
        DaysToFirstPayment = 30,
        LateFeeType = LateFeeTypes.Percent,
        LateFeeValue = 5m,
        LateFeeMinimum = 5m,
        LateFeeMaximum = 25m,
        OnTimePaymentPercent = 90m,
        ReportToCreditBureaus = false,
        DelinquencySteps =
        [
            new() { DaysLate = 10, ActionCode = DelinquencyActionCodes.Email, TemplateCode = "LATE-EMAIL-1" },
            new() { DaysLate = 15, ActionCode = DelinquencyActionCodes.Call },
            new() { DaysLate = 20, ActionCode = DelinquencyActionCodes.Letter }, // template uploaded by staff later
            new() { DaysLate = 30, ActionCode = DelinquencyActionCodes.LateFee },
        ],
    };
}
