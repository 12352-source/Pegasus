using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LoanDailyInterestConfiguration : IEntityTypeConfiguration<LoanDailyInterest>
{
    public void Configure(EntityTypeBuilder<LoanDailyInterest> b)
    {
        b.HasKey(d => d.LoanDailyInterestId);
        b.HasOne<Loan>().WithMany().HasForeignKey(d => d.LoanId);
        b.HasOne<AccrualRun>().WithMany().HasForeignKey(d => d.AccrualRunId);
        b.HasIndex(d => new { d.LoanId, d.InterestDate }).IsUnique(); // a day is never charged twice
        b.Property(d => d.PrincipalBalance).Money();
        b.Property(d => d.AnnualRate).Rate();
        b.Property(d => d.InterestAmount).HasPrecision(19, 2);
        b.Check("DaysInYear", "[DaysInYear] IN (365, 366)");
    }
}

public class AccrualRunConfiguration : IEntityTypeConfiguration<AccrualRun>
{
    public void Configure(EntityTypeBuilder<AccrualRun> b)
    {
        b.HasKey(r => r.AccrualRunId);
        b.Property(r => r.TotalInterest).HasPrecision(19, 2);
        b.HasIndex(r => r.AsOfDate);
    }
}
