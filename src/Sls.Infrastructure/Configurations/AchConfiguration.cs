using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class AchFileConfiguration : IEntityTypeConfiguration<AchFile>
{
    public void Configure(EntityTypeBuilder<AchFile> b)
    {
        b.HasKey(f => f.AchFileId);
        b.HasOne(f => f.Lender).WithMany().HasForeignKey(f => f.LenderId);
        b.Property(f => f.Direction).Code(1, fixedLength: true);
        b.CheckIn(nameof(AchFile.Direction), AchFileDirections.All);
        b.Property(f => f.FileName).HasMaxLength(100);
        b.Property(f => f.FileIdModifier).Code(1, fixedLength: true);
        b.Property(f => f.TotalDebit).Money();
        b.Property(f => f.ContentHash).Code(64, fixedLength: true);
        b.Property(f => f.Content).HasColumnType("varbinary(max)"); // the whole file, already encrypted by the service
        b.Property(f => f.Status).Code(12);
        b.CheckIn(nameof(AchFile.Status), AchFileStatuses.All);
        b.Property(f => f.Problem).HasMaxLength(500);
        b.HasIndex(f => new { f.LenderId, f.Direction, f.ContentHash }).IsUnique(); // the same bytes are never built or loaded twice
        b.HasIndex(f => new { f.LenderId, f.EffectiveEntryDate });
    }
}

public class AchEntryConfiguration : IEntityTypeConfiguration<AchEntry>
{
    public void Configure(EntityTypeBuilder<AchEntry> b)
    {
        b.HasKey(e => e.AchEntryId);
        b.HasOne(e => e.AchFile).WithMany().HasForeignKey(e => e.AchFileId);
        b.HasOne<Loan>().WithMany().HasForeignKey(e => e.LoanId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<BillingGroup>().WithMany().HasForeignKey(e => e.BillingGroupId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<BillingStatement>().WithMany().HasForeignKey(e => e.BillingStatementId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<LoanAchAuthorization>().WithMany().HasForeignKey(e => e.LoanAchAuthorizationId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Payment>().WithMany().HasForeignKey(e => e.PaymentId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<GroupPayment>().WithMany().HasForeignKey(e => e.GroupPaymentId).OnDelete(DeleteBehavior.NoAction);
        b.Property(e => e.TraceNumber).Code(15, fixedLength: true);
        b.HasIndex(e => e.TraceNumber).IsUnique();
        b.Property(e => e.EntryClass).Code(3, fixedLength: true);
        b.CheckIn(nameof(AchEntry.EntryClass), AchEntryClasses.All);
        b.Property(e => e.TransactionCode).Code(2, fixedLength: true);
        b.Property(e => e.Amount).Money();
        b.Check("AchEntryAmount", "[Amount] >= 0");
        b.Check("AchEntryTarget", "[LoanId] IS NOT NULL OR [BillingGroupId] IS NOT NULL");
        b.Property(e => e.Status).Code(10);
        b.CheckIn(nameof(AchEntry.Status), AchEntryStatuses.All);
        b.Property(e => e.Problem).HasMaxLength(300);
        b.HasIndex(e => e.AchFileId);
        b.HasIndex(e => e.BillingStatementId).IsUnique().HasFilter("[BillingStatementId] IS NOT NULL"); // one entry per bill, ever
        b.HasIndex(e => e.LoanId);
    }
}
