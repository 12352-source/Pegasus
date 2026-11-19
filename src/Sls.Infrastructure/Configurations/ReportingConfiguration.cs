using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LoanTransactionConfiguration : IEntityTypeConfiguration<LoanTransaction>
{
    public void Configure(EntityTypeBuilder<LoanTransaction> b)
    {
        b.HasKey(t => t.LoanTransactionId);
        b.HasOne(t => t.Loan).WithMany().HasForeignKey(t => t.LoanId);
        b.HasOne(t => t.Payment).WithMany().HasForeignKey(t => t.PaymentId);
        b.HasOne<AccrualRun>().WithMany().HasForeignKey(t => t.AccrualRunId);
        b.HasOne<LoanDelinquencyAction>().WithMany().HasForeignKey(t => t.LoanDelinquencyActionId);
        b.HasOne<LoanLateFee>().WithMany().HasForeignKey(t => t.LoanLateFeeId);
        b.Property(t => t.TransactionType).Code(10);
        b.CheckIn(nameof(LoanTransaction.TransactionType), TransactionTypes.All);
        b.Property(t => t.PrincipalChange).Money();
        b.Property(t => t.InterestChange).HasPrecision(19, 2);
        b.Property(t => t.LateFeeChange).Money();
        b.Property(t => t.ReturnedFeeChange).Money();
        b.Property(t => t.SkipTraceFeeChange).Money();
        b.HasOne(t => t.LoanFee).WithMany().HasForeignKey(t => t.LoanFeeId);
        b.Property(t => t.Note).HasMaxLength(200);
        b.HasIndex(t => t.LoanId);
    }
}

public class LoanBalanceSnapshotConfiguration : IEntityTypeConfiguration<LoanBalanceSnapshot>
{
    public void Configure(EntityTypeBuilder<LoanBalanceSnapshot> b)
    {
        b.HasKey(s => new { s.BusinessDate, s.LoanId });
        b.HasOne<Loan>().WithMany().HasForeignKey(s => s.LoanId);
        b.HasOne<Lender>().WithMany().HasForeignKey(s => s.LenderId);
        b.Property(s => s.PrincipalBalance).Money();
        b.Property(s => s.InterestBalance).HasPrecision(19, 2);
        b.Property(s => s.LateFeeBalance).Money();
        b.Property(s => s.ReturnedFeeBalance).Money();
        b.Property(s => s.SkipTraceFeeBalance).Money();
        b.HasIndex(s => new { s.BusinessDate, s.LenderId }); // the per-lender report
    }
}

public class CashNonCashRunConfiguration : IEntityTypeConfiguration<CashNonCashRun>
{
    public void Configure(EntityTypeBuilder<CashNonCashRun> b)
    {
        b.HasKey(r => r.CashNonCashRunId);
        b.HasIndex(r => r.BusinessDate).IsUnique();
    }
}

public class CashNonCashAdviceConfiguration : IEntityTypeConfiguration<CashNonCashAdvice>
{
    public void Configure(EntityTypeBuilder<CashNonCashAdvice> b)
    {
        b.HasKey(a => a.CashNonCashAdviceId);
        b.HasOne(a => a.Run).WithMany().HasForeignKey(a => a.CashNonCashRunId);
        b.HasOne<Loan>().WithMany().HasForeignKey(a => a.LoanId);
        b.HasOne<Lender>().WithMany().HasForeignKey(a => a.LenderId);
        b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.ReviewedByUserId);
        b.Property(a => a.Balance).Code(10);
        b.CheckIn(nameof(CashNonCashAdvice.Balance), BalanceNames.All);
        b.Property(a => a.AdviceType).Code(20);
        b.CheckIn(nameof(CashNonCashAdvice.AdviceType), AdviceTypes.All);
        b.Property(a => a.Status).Code(10);
        b.CheckIn(nameof(CashNonCashAdvice.Status), AdviceStatuses.All);
        b.Property(a => a.BalanceChange).HasPrecision(19, 2);
        b.Property(a => a.TransactionTotal).HasPrecision(19, 2);
        b.Property(a => a.Difference).HasPrecision(19, 2);
        b.Property(a => a.ReviewNote).HasMaxLength(1000);
        b.HasIndex(a => a.Status); // the Home page's open advice warning
    }
}

public class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> b)
    {
        b.HasKey(s => s.SettingKey);
        b.Property(s => s.SettingKey).Code(50);
        b.Property(s => s.Value).HasMaxLength(200);
    }
}
