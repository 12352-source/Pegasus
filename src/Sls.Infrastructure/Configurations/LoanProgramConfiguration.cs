using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LoanProgramConfiguration : IEntityTypeConfiguration<LoanProgram>
{
    public void Configure(EntityTypeBuilder<LoanProgram> b)
    {
        b.HasKey(p => p.LoanTypeCode);
        b.Property(p => p.LoanTypeCode).Code(10);
        // Lets Loan point at (LoanTypeCode, LenderId), so a loan's lender always matches its program's.
        b.HasAlternateKey(p => new { p.LoanTypeCode, p.LenderId });
        b.HasOne(p => p.Lender).WithMany(l => l.Programs).HasForeignKey(p => p.LenderId);

        b.Property(p => p.LoanProgramName).HasMaxLength(100);
        b.Property(p => p.MinimumPaymentAmount).Money();
        b.Property(p => p.RateType).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanProgram.RateType), RateTypes.All);
        b.Property(p => p.FixedInterestRate).Rate();
        b.HasOne(p => p.VariableRateSchedule).WithMany().HasForeignKey(p => p.VariableRateScheduleId);
        // "Fixed needs a rate, variable needs a schedule" is checked by the page and the loan load, so
        // programs added before these columns existed can still be opened and fixed.
        b.Check("RateSource", "[FixedInterestRate] IS NULL OR [VariableRateScheduleId] IS NULL");
        b.Check("FixedInterestRate", "[FixedInterestRate] IS NULL OR [FixedInterestRate] >= 0");
        b.Check("MaximumRepaymentTermMonths", "[MaximumRepaymentTermMonths] > 0");
        b.Check("DaysToFirstPayment", "[DaysToFirstPayment] >= 0");

        b.Property(p => p.LateFeeType).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanProgram.LateFeeType), LateFeeTypes.All);
        b.Property(p => p.LateFeeValue).HasPrecision(19, 6);
        b.Property(p => p.LateFeeMinimum).Money();
        b.Property(p => p.LateFeeMaximum).Money();
        b.Check("LateFeeRange", "[LateFeeMinimum] IS NULL OR [LateFeeMaximum] IS NULL OR [LateFeeMaximum] >= [LateFeeMinimum]");
        b.Property(p => p.LateFeeLifetimeMaximum).Money();
        b.Property(p => p.ReturnedPaymentFeeAmount).Money();
        b.Property(p => p.ReturnedPaymentFeeMaximum).Money();
        b.Property(p => p.SkipTraceFeeAmount).Money();
        b.Property(p => p.SkipTraceFeeMaximum).Money();
        b.Check("ReturnedPaymentFeeRange", "[ReturnedPaymentFeeAmount] >= 0 AND ([ReturnedPaymentFeeMaximum] IS NULL OR [ReturnedPaymentFeeMaximum] >= [ReturnedPaymentFeeAmount])");
        b.Check("SkipTraceFeeRange", "[SkipTraceFeeAmount] >= 0 AND ([SkipTraceFeeMaximum] IS NULL OR [SkipTraceFeeMaximum] >= [SkipTraceFeeAmount])");
        b.Check("LateFeeLifetimeRange", "[LateFeeLifetimeMaximum] IS NULL OR [LateFeeMaximum] IS NULL OR [LateFeeLifetimeMaximum] >= [LateFeeMaximum]");
        b.Property(p => p.MinimumPastDueAmount).Money();
        b.Check("MinimumPastDueAmount", "[MinimumPastDueAmount] >= 0");

        b.Property(p => p.OnTimePaymentPercent).Rate();
        b.Check("OnTimePaymentPercent", "[OnTimePaymentPercent] > 0 AND [OnTimePaymentPercent] <= 100");
        b.Check(nameof(LoanProgram.AchDebitDaysBeforeDue), $"[AchDebitDaysBeforeDue] <= {NachaRules.MaximumDebitDaysBeforeDue}");
        // Q-97. The default fills in existing programs; a new program always sends its own value.
        b.Property(p => p.BillDaysBeforeDue).HasDefaultValue(BillRules.DefaultBillDaysBeforeDue).HasSentinel((byte)0);
        b.Check(nameof(LoanProgram.BillDaysBeforeDue), $"[BillDaysBeforeDue] BETWEEN {BillRules.MinBillDaysBeforeDue} AND {BillRules.MaxBillDaysBeforeDue}");
        b.Property(p => p.DisclosureTemplateCode).Code(20);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(p => p.DisclosureTemplateCode);
        b.Property(p => p.RepaymentNoticeEmailTemplateCode).Code(20);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(p => p.RepaymentNoticeEmailTemplateCode);
        b.Property(p => p.DisclosureRepaymentTerms).HasMaxLength(1000);
        b.Property(p => p.DisclosureNotices).HasMaxLength(2000);

        b.Property(p => p.LoadsIntoDefermentTypeCode).Code(10);
        b.HasOne<DefermentType>().WithMany().HasForeignKey(p => p.LoadsIntoDefermentTypeCode);
        b.Check("DefaultDefermentMonths", "[DefaultDefermentMonths] IS NULL OR [DefaultDefermentMonths] BETWEEN 0 AND 240");
        b.Property(p => p.ForgivenessMethod).Code(8).HasDefaultValue(ForgivenessMethods.None);
        b.CheckIn(nameof(LoanProgram.ForgivenessMethod), ForgivenessMethods.All);
        b.Property(p => p.RefundBasis).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanProgram.RefundBasis), RefundBases.All, nullable: true);
        b.Property(p => p.StopPausesTerm).HasDefaultValue(true).HasSentinel(true);
        b.Property(p => p.ForgivenessPaymentCode).Code(10);
        b.HasOne<PaymentApplicationCode>().WithMany().HasForeignKey(p => p.ForgivenessPaymentCode).OnDelete(DeleteBehavior.NoAction);

        b.Property(p => p.Metro2PortfolioType).Code(1, fixedLength: true);
        b.Property(p => p.Metro2AccountType).Code(2, fixedLength: true);
        b.Check("Metro2Fields", "[ReportToCreditBureaus] = 0 OR ([Metro2PortfolioType] IS NOT NULL AND [Metro2AccountType] IS NOT NULL)");
    }
}

public class LoanProgramDelinquencyStepConfiguration : IEntityTypeConfiguration<LoanProgramDelinquencyStep>
{
    public void Configure(EntityTypeBuilder<LoanProgramDelinquencyStep> b)
    {
        b.HasKey(s => s.DelinquencyStepId);
        b.HasOne(s => s.Program).WithMany(p => p.DelinquencySteps).HasForeignKey(s => s.LoanTypeCode);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(s => s.TemplateCode);

        b.Property(s => s.ActionCode).Code(10);
        b.CheckIn(nameof(LoanProgramDelinquencyStep.ActionCode), DelinquencyActionCodes.All);
        b.Property(s => s.TemplateCode).Code(20);
        b.Check("DaysLate", "[DaysLate] > 0");
        b.HasIndex(s => new { s.LoanTypeCode, s.DaysLate, s.ActionCode }).IsUnique();
    }
}

public class VariableRateScheduleConfiguration : IEntityTypeConfiguration<VariableRateSchedule>
{
    public void Configure(EntityTypeBuilder<VariableRateSchedule> b)
    {
        b.HasKey(s => s.VariableRateScheduleId);
        b.Property(s => s.Label).HasMaxLength(50);
        b.HasIndex(s => s.Label).IsUnique();
    }
}

public class VariableRateEntryConfiguration : IEntityTypeConfiguration<VariableRateEntry>
{
    public void Configure(EntityTypeBuilder<VariableRateEntry> b)
    {
        b.HasKey(e => e.VariableRateEntryId);
        b.HasOne(e => e.Schedule).WithMany(s => s.Entries).HasForeignKey(e => e.VariableRateScheduleId);
        b.Property(e => e.Rate).Rate();
        b.Check("Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
        b.Check("Rate", "[Rate] >= 0");
        // Overlapping ranges can't be expressed as a CHECK; the application rejects them on save.
        b.HasIndex(e => new { e.VariableRateScheduleId, e.StartDate }).IsUnique();
    }
}
