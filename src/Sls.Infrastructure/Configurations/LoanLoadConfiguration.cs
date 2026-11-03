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
