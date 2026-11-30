using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LoanConfiguration : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> b)
    {
        b.HasKey(l => l.LoanId);
        b.Property(l => l.LoanNumber).Code(8, fixedLength: true);
        b.HasIndex(l => l.LoanNumber).IsUnique();
        b.Check("LoanNumber", ModelBuilderExtensions.AllDigits("LoanNumber", 8));
        b.Property(l => l.SourceAgencyCode).Code(10);
        b.Property(l => l.SourceLoanId).Code(50);
        b.HasIndex(l => new { l.SourceAgencyCode, l.SourceLoanId }).IsUnique(); // R-29: unique within the agency
        b.Property(l => l.SourceAccountNumber).Code(50);
        b.HasIndex(l => new { l.SourceAgencyCode, l.SourceAccountNumber }).IsUnique() // R-31: optional, unique within the agency
            .HasFilter("[SourceAccountNumber] IS NOT NULL");

        b.HasOne(l => l.Lender).WithMany().HasForeignKey(l => l.LenderId);
        b.HasOne(l => l.Program).WithMany()
            .HasForeignKey(l => new { l.LoanTypeCode, l.LenderId })
            .HasPrincipalKey(p => new { p.LoanTypeCode, p.LenderId });
        b.Property(l => l.LoanTypeCode).Code(10);

        b.Property(l => l.LoanStatus).Code(10);
        b.CheckIn(nameof(Loan.LoanStatus), LoanStatuses.All);
        b.HasIndex(l => new { l.LoanStatus, l.NextPaymentDueDate }); // nightly delinquency job

        b.Property(l => l.OriginalPrincipalAmount).Money();
        b.Property(l => l.AcademicPeriodStart).HasColumnType("date");
        b.Property(l => l.AcademicPeriodEnd).HasColumnType("date");
        b.Check("AcademicPeriod", "[AcademicPeriodEnd] IS NULL OR [AcademicPeriodStart] IS NULL OR [AcademicPeriodEnd] >= [AcademicPeriodStart]");
        b.Property(l => l.PrincipalBalance).Money();
        b.Property(l => l.RateType).Code(1, fixedLength: true);
        b.CheckIn(nameof(Loan.RateType), RateTypes.All);
        b.Property(l => l.CurrentInterestRate).Rate();
        b.HasOne(l => l.VariableRateSchedule).WithMany().HasForeignKey(l => l.VariableRateScheduleId);
        b.Check("VariableRateSchedule", "[RateType] <> 'V' OR [VariableRateScheduleId] IS NOT NULL");

        b.Property(l => l.InterestAccrued).HasPrecision(19, 2);
        b.Property(l => l.InterestPaid).Money();
        b.Property(l => l.LateFeeAssessed).Money();
        b.Property(l => l.LateFeeWaived).Money();
        b.Property(l => l.ReturnedFeeAssessed).Money();
        b.Property(l => l.ReturnedFeePaid).Money();
        b.Property(l => l.ReturnedFeeWaived).Money();
        b.Property(l => l.SkipTraceFeeAssessed).Money();
        b.Property(l => l.SkipTraceFeePaid).Money();
        b.Property(l => l.SkipTraceFeeWaived).Money();
        b.Property(l => l.LateFeePaid).Money();

        b.Check("PaymentDueDay", "[PaymentDueDay] BETWEEN 1 AND 28");
        b.Property(l => l.PartialPaymentAmount).Money();
        b.Property(l => l.AmountPastDue).Money();

        b.HasOne(l => l.CurrentPaymentTerm).WithMany().HasForeignKey(l => l.CurrentPaymentTermId);

        b.Property(l => l.PaymentMethod).Code(1, fixedLength: true);
        b.CheckIn(nameof(Loan.PaymentMethod), PaymentMethods.All);
        b.Property(l => l.AchRoutingNumber).Code(9, fixedLength: true);
        b.Property(l => l.AchAccountNumber).Encrypted();
        b.Property(l => l.AchAccountType).Code(1, fixedLength: true).HasDefaultValue(BankAccountTypes.Checking);
        b.CheckIn(nameof(Loan.AchAccountType), BankAccountTypes.All);
        b.Property(l => l.AchRateDiscountApplied).Rate();
        b.Check("AchRateDiscountApplied", "[AchRateDiscountApplied] >= 0");
        b.Check("AchDetails", "[PaymentMethod] <> 'A' OR ([AchRoutingNumber] IS NOT NULL AND [AchAccountNumber] IS NOT NULL)");

        b.HasOne(l => l.BillingGroup).WithMany(g => g.Loans).HasForeignKey(l => l.BillingGroupId); // Q-96
    }
}

public class LoanPartyConfiguration : IEntityTypeConfiguration<LoanParty>
{
    public void Configure(EntityTypeBuilder<LoanParty> b)
    {
        b.HasKey(p => p.LoanPartyId);
        b.HasOne(p => p.Loan).WithMany(l => l.Parties).HasForeignKey(p => p.LoanId);
        b.HasOne(p => p.Person).WithMany(p => p.LoanParties).HasForeignKey(p => p.PersonId);

        b.Property(p => p.Role).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanParty.Role), PartyRoles.All);
        b.Property(p => p.Metro2EcoaCode).Code(1, fixedLength: true);

        // Together these allow at most 1 borrower, 1 cosigner and 3 references per loan.
        // "At least one borrower" is checked by the loan load, since a constraint can't express it.
        b.Check("Sequence", "([Role] IN ('B','C') AND [Sequence] = 1) OR ([Role] = 'R' AND [Sequence] BETWEEN 1 AND 3)");
        b.HasIndex(p => new { p.LoanId, p.Role, p.Sequence }).IsUnique();
        b.HasIndex(p => new { p.LoanId, p.PersonId }).IsUnique();
    }
}

public class PaymentTermConfiguration : IEntityTypeConfiguration<PaymentTerm>
{
    public void Configure(EntityTypeBuilder<PaymentTerm> b)
    {
        b.HasKey(t => t.PaymentTermId);
        b.HasOne(t => t.Loan).WithMany(l => l.PaymentTerms).HasForeignKey(t => t.LoanId);
        b.Property(t => t.ExpectedPaymentAmount).Money();
        b.Check("ExpectedPaymentAmount", "[ExpectedPaymentAmount] > 0");
        b.Check("NumberOfPayments", "[NumberOfPayments] > 0");
        b.Property(t => t.IsReducedPayment).HasDefaultValue(false);

        b.Property(t => t.AnnualPercentageRate).Rate();
        b.Property(t => t.AmountFinanced).Money();
        b.Property(t => t.FinanceCharge).Money();
        b.Property(t => t.TotalOfPayments).Money();
        b.Property(t => t.FinalPaymentAmount).Money();
        b.Property(t => t.DisclosureStatus).Code(10);
        b.CheckIn(nameof(PaymentTerm.DisclosureStatus), DisclosureStatuses.All);
        b.HasIndex(t => t.DisclosureStatus).HasFilter("[DisclosureStatus] IS NOT NULL"); // the nightly letter run
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.HasKey(p => p.PaymentId);
        b.HasOne(p => p.Loan).WithMany(l => l.Payments).HasForeignKey(p => p.LoanId);

        b.Property(p => p.InterestAmount).Money();
        b.Property(p => p.LateFeeAmount).Money();
        b.Property(p => p.ReturnedFeeAmount).Money();
        b.Property(p => p.SkipTraceFeeAmount).Money();
        b.Property(p => p.AchReturnCode).Code(3, fixedLength: true);
        b.Property(p => p.ReversalReason).Code(10);
        b.CheckIn(nameof(Payment.ReversalReason), ReversalReasons.All, nullable: true);
        b.Property(p => p.PrincipalAmount).Money();
        b.Property(p => p.TotalAmount).Money()
            .HasComputedColumnSql("[InterestAmount] + [LateFeeAmount] + [ReturnedFeeAmount] + [SkipTraceFeeAmount] + [PrincipalAmount]", stored: true);

        b.Property(p => p.PaymentSource).Code(1, fixedLength: true);
        b.CheckIn(nameof(Payment.PaymentSource), PaymentSources.All);
        b.Property(p => p.PartialBefore).Money();
        b.Property(p => p.PartialAfter).Money();
        b.Check("MonthsAdvanced", "[MonthsAdvanced] >= 0");
        b.HasIndex(p => new { p.LoanId, p.EffectiveDate });

        b.Property(p => p.ApplicationCode).Code(10);
        b.HasOne(p => p.Code).WithMany().HasForeignKey(p => p.ApplicationCode).OnDelete(DeleteBehavior.Restrict);
        b.Property(p => p.ApplicationMethod).Code(10).HasDefaultValue(ApplicationMethods.Standard);
        b.CheckIn(nameof(Payment.ApplicationMethod), ApplicationMethods.All);
        // The default is for payments posted before codes existed. True is the sentinel, so a false is always sent.
        b.Property(p => p.AdvancesDueDate).HasDefaultValue(true).HasSentinel(true);
        b.Property(p => p.IsForgiveness).HasDefaultValue(false);

        b.HasOne(p => p.GroupPayment).WithMany(g => g.Pieces).HasForeignKey(p => p.GroupPaymentId); // Q-96
    }
}

public class PaymentApplicationCodeConfiguration : IEntityTypeConfiguration<PaymentApplicationCode>
{
    public void Configure(EntityTypeBuilder<PaymentApplicationCode> b)
    {
        b.HasKey(c => c.ApplicationCode);
        b.Property(c => c.ApplicationCode).Code(10);
        b.Property(c => c.Description).HasMaxLength(100);
        b.Property(c => c.ApplicationMethod).Code(10);
        b.CheckIn(nameof(PaymentApplicationCode.ApplicationMethod), ApplicationMethods.All);
        b.Property(c => c.IsForgiveness).HasDefaultValue(false);
    }
}

public class LoanDelinquencyActionConfiguration : IEntityTypeConfiguration<LoanDelinquencyAction>
{
    public void Configure(EntityTypeBuilder<LoanDelinquencyAction> b)
    {
        b.HasKey(a => a.LoanDelinquencyActionId);
        b.HasOne(a => a.Loan).WithMany(l => l.DelinquencyActions).HasForeignKey(a => a.LoanId);
        b.HasOne(a => a.DelinquencyStep).WithMany().HasForeignKey(a => a.DelinquencyStepId);
        b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.CompletedByUserId);

        b.Property(a => a.ActionCode).Code(10);
        b.CheckIn(nameof(LoanDelinquencyAction.ActionCode), DelinquencyActionCodes.All);
        b.Property(a => a.Status).Code(10);
        b.CheckIn(nameof(LoanDelinquencyAction.Status), DelinquencyActionStatuses.All);
        b.Property(a => a.Outcome).Code(20);
        b.Property(a => a.LateFeeAmount).Money();
        b.Property(a => a.Notes).HasMaxLength(1000);

        // A step is "done" on a loan while one firing counts (Q-86); re-arming sets CountsAsFired to 0 and the step can fire again.
        b.HasIndex(a => new { a.LoanId, a.DelinquencyStepId }).IsUnique().HasFilter("[CountsAsFired] = 1");
        b.Property(a => a.CountsAsFired).HasDefaultValue(true);
        b.HasIndex(a => new { a.Status, a.ActionCode }); // call queue
    }
}

public class LoanLateFeeConfiguration : IEntityTypeConfiguration<LoanLateFee>
{
    public void Configure(EntityTypeBuilder<LoanLateFee> b)
    {
        b.HasKey(f => f.LoanLateFeeId);
        b.HasOne(f => f.Loan).WithMany().HasForeignKey(f => f.LoanId);
        b.HasOne<LoanProgramDelinquencyStep>().WithMany().HasForeignKey(f => f.DelinquencyStepId).OnDelete(DeleteBehavior.NoAction);
        b.Property(f => f.ScheduledPayment).Money();
        b.Property(f => f.PartialDeducted).Money();
        b.Property(f => f.BaseAmount).Money();
        b.Property(f => f.FeeBeforeLimits).Money();
        b.Property(f => f.FeeAmount).Money();
        b.Property(f => f.WaivedAmount).Money();
        b.Check("WaivedAmount", "[WaivedAmount] >= 0 AND [WaivedAmount] <= [FeeAmount]");
        // One fee per missed installment, ever (Q-113).
        b.HasIndex(f => new { f.LoanId, f.InstallmentDueDate }).IsUnique();
    }
}

public class LoanFeeConfiguration : IEntityTypeConfiguration<LoanFee>
{
    public void Configure(EntityTypeBuilder<LoanFee> b)
    {
        b.HasKey(f => f.LoanFeeId);
        b.HasOne(f => f.Loan).WithMany().HasForeignKey(f => f.LoanId);
        b.HasOne<Payment>().WithMany().HasForeignKey(f => f.PaymentId).OnDelete(DeleteBehavior.NoAction);
        b.Property(f => f.FeeTypeCode).Code(10);
        b.CheckIn(nameof(LoanFee.FeeTypeCode), LoanFeeTypes.All);
        b.Property(f => f.Amount).Money();
        b.Property(f => f.WaivedAmount).Money();
        b.Property(f => f.Reason).HasMaxLength(500);
        b.Check("LoanFeeAmount", "[Amount] > 0 AND [WaivedAmount] >= 0 AND [WaivedAmount] <= [Amount]");
        b.HasIndex(f => f.LoanId);
        // One returned payment fee for each returned payment, ever (Q-137c).
        b.HasIndex(f => f.PaymentId).IsUnique().HasFilter("[PaymentId] IS NOT NULL");
    }
}

public class LoanFeeWaiverConfiguration : IEntityTypeConfiguration<LoanFeeWaiver>
{
    public void Configure(EntityTypeBuilder<LoanFeeWaiver> b)
    {
        b.HasKey(w => w.LoanFeeWaiverId);
        b.HasOne(w => w.Fee).WithMany().HasForeignKey(w => w.LoanFeeId);
        b.Property(w => w.Amount).Money();
        b.Check("Amount", "[Amount] > 0");
        b.Property(w => w.Reason).HasMaxLength(500);
        b.Property(w => w.ReversalReason).HasMaxLength(500);
        b.HasIndex(w => w.LoanFeeId);
    }
}

public class LoanDelinquencyDeliveryConfiguration : IEntityTypeConfiguration<LoanDelinquencyDelivery>
{
    public void Configure(EntityTypeBuilder<LoanDelinquencyDelivery> b)
    {
        b.HasKey(d => d.LoanDelinquencyDeliveryId);
        b.HasOne(d => d.Action).WithMany().HasForeignKey(d => d.LoanDelinquencyActionId);
        b.HasOne<Person>().WithMany().HasForeignKey(d => d.PersonId);
        b.HasOne<GeneratedLetter>().WithMany().HasForeignKey(d => d.GeneratedLetterId);
        b.Property(d => d.RoleCode).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanDelinquencyDelivery.RoleCode), [PartyRoles.Borrower, PartyRoles.Cosigner]);
        b.Property(d => d.Channel).Code(1, fixedLength: true);
        b.CheckIn(nameof(LoanDelinquencyDelivery.Channel), [CorrespondenceChannels.Email, CorrespondenceChannels.LateLetter]);
        b.Property(d => d.Status).Code(10);
        b.CheckIn(nameof(LoanDelinquencyDelivery.Status), DeliveryStatuses.All);
        b.Property(d => d.Detail).HasMaxLength(300);
        b.HasIndex(d => new { d.LoanDelinquencyActionId, d.PersonId, d.Channel }).IsUnique(); // one delivery per person per action
    }
}

public class LoanLateFeeWaiverConfiguration : IEntityTypeConfiguration<LoanLateFeeWaiver>
{
    public void Configure(EntityTypeBuilder<LoanLateFeeWaiver> b)
    {
        b.HasKey(w => w.LoanLateFeeWaiverId);
        b.HasOne(w => w.LateFee).WithMany().HasForeignKey(w => w.LoanLateFeeId);
        b.Property(w => w.Amount).Money();
        b.Check("Amount", "[Amount] > 0");
        b.Property(w => w.Reason).HasMaxLength(200);
        b.Property(w => w.ReversalReason).HasMaxLength(200);
        b.HasIndex(w => w.LoanLateFeeId);
    }
}

public class LoanScraBenefitConfiguration : IEntityTypeConfiguration<LoanScraBenefit>
{
    public void Configure(EntityTypeBuilder<LoanScraBenefit> b)
    {
        b.HasKey(s => s.LoanScraBenefitId);
        b.HasOne(s => s.Loan).WithMany().HasForeignKey(s => s.LoanId);
        b.Property(s => s.Note).HasMaxLength(300);
        b.Property(s => s.CancelReason).HasMaxLength(200);
        b.Check("ScraDates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
        b.HasIndex(s => s.LoanId);
    }
}
