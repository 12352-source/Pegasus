using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class ApiClientConfiguration : IEntityTypeConfiguration<ApiClient>
{
    public void Configure(EntityTypeBuilder<ApiClient> b)
    {
        b.HasKey(c => c.ApiClientId);
        b.Property(c => c.Name).HasMaxLength(100);
        b.HasIndex(c => c.Name).IsUnique();
        b.Property(c => c.AgencyCode).Code(10);
        b.Property(c => c.KeyHash).HasMaxLength(32).IsFixedLength();
        b.HasIndex(c => c.KeyHash).IsUnique();
        b.Property(c => c.KeyPrefix).Code(12);
        b.Property(c => c.CanLoadLoans).HasDefaultValue(true);
        b.HasOne(c => c.AppUser).WithMany().HasForeignKey(c => c.AppUserId);
        b.HasIndex(c => c.AppUserId).IsUnique().HasFilter("[AppUserId] IS NOT NULL");
    }
}

public class LoanLoadBatchConfiguration : IEntityTypeConfiguration<LoanLoadBatch>
{
    public void Configure(EntityTypeBuilder<LoanLoadBatch> b)
    {
        b.HasKey(x => x.LoanLoadBatchId);
        b.HasOne(x => x.ApiClient).WithMany().HasForeignKey(x => x.ApiClientId);
        b.Property(x => x.BatchId).Code(50);
        b.HasIndex(x => x.BatchId);
        b.HasIndex(x => x.ReceivedAtUtc);
    }
}

public class LoanLoadResultConfiguration : IEntityTypeConfiguration<LoanLoadResult>
{
    public void Configure(EntityTypeBuilder<LoanLoadResult> b)
    {
        b.HasKey(x => x.LoanLoadResultId);
        b.HasOne(x => x.Batch).WithMany(x => x.Results).HasForeignKey(x => x.LoanLoadBatchId);
        b.HasOne<Loan>().WithMany().HasForeignKey(x => x.LoanId);
        b.Property(x => x.SourceLoanId).Code(50);
        b.HasIndex(x => x.SourceLoanId);
        b.Property(x => x.Status).Code(10);
        b.CheckIn(nameof(LoanLoadResult.Status), LoanLoadStatuses.All);
    }
}

public class LoanAchAuthorizationConfiguration : IEntityTypeConfiguration<LoanAchAuthorization>
{
    public void Configure(EntityTypeBuilder<LoanAchAuthorization> b)
    {
        b.HasKey(x => x.LoanAchAuthorizationId);
        b.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId);
        b.HasOne(x => x.ApiClient).WithMany().HasForeignKey(x => x.ApiClientId);
        b.HasIndex(x => x.LoanId);
        b.Property(x => x.Action).Code(6);
        b.CheckIn(nameof(LoanAchAuthorization.Action), AchAuthorizationActions.All);
        b.Property(x => x.EntryClass).Code(3, fixedLength: true);
        b.CheckIn(nameof(LoanAchAuthorization.EntryClass), AchEntryClasses.All);
        b.Property(x => x.IpAddress).Code(45);
        b.Property(x => x.AgreementVersion).HasMaxLength(50);
        b.Property(x => x.RoutingNumber).Code(9, fixedLength: true);
        b.Property(x => x.AccountLast4).Code(4, fixedLength: true);
    }
}

public class EmailChangeNoticeConfiguration : IEntityTypeConfiguration<EmailChangeNotice>
{
    public void Configure(EntityTypeBuilder<EmailChangeNotice> b)
    {
        b.HasKey(x => x.EmailChangeNoticeId);
        b.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId);
        b.HasOne(x => x.ApiClient).WithMany().HasForeignKey(x => x.ApiClientId);
        b.Property(x => x.SendTo).HasMaxLength(254);
        b.HasIndex(x => x.SentAtUtc); // the email sender looks for unsent ones
    }
}
