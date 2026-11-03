using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LoanCreditReportHistoryConfiguration : IEntityTypeConfiguration<LoanCreditReportHistory>
{
    public void Configure(EntityTypeBuilder<LoanCreditReportHistory> b)
    {
        b.ToTable("LoanCreditReportHistory");
        b.HasKey(h => h.LoanCreditReportHistoryId);
        b.HasOne(h => h.Loan).WithMany(l => l.CreditReportHistory).HasForeignKey(h => h.LoanId);
        b.HasOne(h => h.Metro2File).WithMany().HasForeignKey(h => h.Metro2FileId);

        b.Property(h => h.AccountStatusCode).Code(2, fixedLength: true);
        b.Property(h => h.PaymentRating).Code(1, fixedLength: true);
        b.Property(h => h.PaymentHistoryProfile).Code(24, fixedLength: true);
        b.Property(h => h.CurrentBalance).Money();
        b.Property(h => h.AmountPastDue).Money();
        b.Property(h => h.ScheduledMonthlyPayment).Money();
        b.Property(h => h.ActualPaymentAmount).Money();
        b.Property(h => h.SpecialCommentCode).Code(2);
        b.Property(h => h.ComplianceConditionCode).Code(2);
        b.Property(h => h.ConsumerInformationIndicator).Code(2);

        b.Check("ReportingMonth", "DAY([ReportingMonth]) = 1");
        b.HasIndex(h => new { h.LoanId, h.ReportingMonth }).IsUnique();
    }
}

public class Metro2FileConfiguration : IEntityTypeConfiguration<Metro2File>
{
    public void Configure(EntityTypeBuilder<Metro2File> b)
    {
        b.HasKey(f => f.Metro2FileId);
        b.HasOne(f => f.Lender).WithMany().HasForeignKey(f => f.LenderId);
        b.Property(f => f.CycleNumber).Code(2);
        b.Property(f => f.Status).Code(10);
        b.CheckIn(nameof(Metro2File.Status), Metro2FileStatuses.All);
        b.HasIndex(f => new { f.LenderId, f.ReportingMonth }).IsUnique();
    }
}
