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
        b.Property(f => f.ResolutionNote).HasMaxLength(500);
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
        b.Property(e => e.ResolutionNote).HasMaxLength(500);
        b.HasOne<AchEntry>().WithMany().HasForeignKey(e => e.RetryOfAchEntryId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(e => e.RetryOfAchEntryId).IsUnique().HasFilter("[RetryOfAchEntryId] IS NOT NULL"); // a debit is retried once; the retry has its own retry if the rule allows
        b.Property(e => e.RetryNote).HasMaxLength(500);
        b.Property(e => e.RetryProblem).HasMaxLength(300);
        b.HasIndex(e => e.AchFileId);
        b.HasIndex(e => e.BillingStatementId).IsUnique().HasFilter("[BillingStatementId] IS NOT NULL"); // one entry per bill, ever
        b.HasIndex(e => e.LoanId);
    }
}

public class AchReturnConfiguration : IEntityTypeConfiguration<AchReturn>
{
    public void Configure(EntityTypeBuilder<AchReturn> b)
    {
        b.HasKey(r => r.AchReturnId);
        b.HasOne(r => r.AchFile).WithMany().HasForeignKey(r => r.AchFileId);
        b.HasOne<AchEntry>().WithMany().HasForeignKey(r => r.AchEntryId).OnDelete(DeleteBehavior.NoAction);
        b.Property(r => r.OriginalTraceNumber).Code(15, fixedLength: true);
        b.Property(r => r.ReturnTraceNumber).Code(15, fixedLength: true);
        b.Property(r => r.ReasonCode).Code(3, fixedLength: true);
        b.Property(r => r.Amount).Money();
        b.Property(r => r.AddendaInformation).HasMaxLength(44);
        b.Property(r => r.RawRecords).HasColumnType("varbinary(max)");
        b.Property(r => r.DuplicateKey).Code(64, fixedLength: true);
        b.HasIndex(r => r.DuplicateKey).IsUnique();
        b.Property(r => r.Disposition).Code(10);
        b.CheckIn(nameof(AchReturn.Disposition), AchReturnDispositions.All);
        b.Property(r => r.ReturnRuleAction).Code(8);
        b.Property(r => r.Problem).HasMaxLength(300);
        b.Property(r => r.ResolutionNote).HasMaxLength(500);
        b.HasIndex(r => r.AchFileId);
        b.HasIndex(r => r.AchEntryId);
        b.HasIndex(r => r.OriginalTraceNumber);
    }
}

public class AchNotificationOfChangeConfiguration : IEntityTypeConfiguration<AchNotificationOfChange>
{
    public void Configure(EntityTypeBuilder<AchNotificationOfChange> b)
    {
        b.HasKey(n => n.AchNotificationId);
        b.HasOne(n => n.AchFile).WithMany().HasForeignKey(n => n.AchFileId);
        b.HasOne<AchEntry>().WithMany().HasForeignKey(n => n.AchEntryId).OnDelete(DeleteBehavior.NoAction);
        b.Property(n => n.OriginalTraceNumber).Code(15, fixedLength: true);
        b.Property(n => n.NoticeTraceNumber).Code(15, fixedLength: true);
        b.Property(n => n.ChangeCode).Code(3, fixedLength: true);
        b.Property(n => n.CorrectedData).HasColumnType("varbinary(max)");
        b.Property(n => n.RawRecords).HasColumnType("varbinary(max)");
        b.Property(n => n.DuplicateKey).Code(64, fixedLength: true);
        b.HasIndex(n => n.DuplicateKey).IsUnique();
        b.Property(n => n.Status).Code(10);
        b.CheckIn(nameof(AchNotificationOfChange.Status), AchNotificationStatuses.All);
        b.Property(n => n.ReviewNote).HasMaxLength(500);
        b.HasIndex(n => n.AchFileId);
        b.HasIndex(n => n.AchEntryId);
    }
}

public class AchSettlementConfiguration : IEntityTypeConfiguration<AchSettlement>
{
    public void Configure(EntityTypeBuilder<AchSettlement> b)
    {
        b.HasKey(s => s.AchSettlementId);
        b.HasOne(s => s.Lender).WithMany().HasForeignKey(s => s.LenderId);
        b.Property(s => s.SettledAmount).Money();
        b.Check("Amount", "[SettledAmount] >= 0");
        b.HasIndex(s => new { s.LenderId, s.EffectiveDate }).IsUnique(); // one figure per lender and day; typing it again replaces it
    }
}

public class AchReturnRuleConfiguration : IEntityTypeConfiguration<AchReturnRule>
{
    public void Configure(EntityTypeBuilder<AchReturnRule> b)
    {
        b.HasKey(r => r.ReasonCode);
        b.Property(r => r.ReasonCode).Code(3, fixedLength: true);
        b.Property(r => r.Description).HasMaxLength(100);
        b.Property(r => r.Action).Code(8);
        b.CheckIn(nameof(AchReturnRule.Action), AchReturnActions.All);
    }
}
