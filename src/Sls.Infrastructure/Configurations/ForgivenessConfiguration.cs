using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class ForgivenessBatchConfiguration : IEntityTypeConfiguration<ForgivenessBatch>
{
    public void Configure(EntityTypeBuilder<ForgivenessBatch> b)
    {
        b.HasKey(x => x.ForgivenessBatchId);
        b.Property(x => x.LoanTypeCode).Code(10);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.LoanTypeCode).HasPrincipalKey(p => p.LoanTypeCode).OnDelete(DeleteBehavior.NoAction);
        b.Property(x => x.Method).Code(8);
        b.CheckIn(nameof(ForgivenessBatch.Method), [ForgivenessMethods.Fixed, ForgivenessMethods.Percent]);
        b.Property(x => x.Percent).HasPrecision(9, 6);
        b.Property(x => x.AmountPerLoan).Money();
        b.Property(x => x.FilterText).HasMaxLength(1000);
        b.Property(x => x.Status).Code(10);
        b.CheckIn(nameof(ForgivenessBatch.Status), ForgivenessBatchStatuses.All);
        b.Property(x => x.TotalAmount).Money();
        b.Property(x => x.Reason).HasMaxLength(200);
        b.Property(x => x.ReversalReason).HasMaxLength(200);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.DiscardedByUserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReversedByUserId).OnDelete(DeleteBehavior.NoAction);
        // A fixed batch has an amount, a percentage batch a percent between 0 (not included) and 100.
        b.Check("Value", "([Method] = 'FIXED' AND [AmountPerLoan] > 0 AND [Percent] IS NULL) OR ([Method] = 'PERCENT' AND [Percent] > 0 AND [Percent] <= 100 AND [AmountPerLoan] IS NULL)");
        b.HasIndex(x => x.Status);
    }
}

public class ForgivenessBatchLoanConfiguration : IEntityTypeConfiguration<ForgivenessBatchLoan>
{
    public void Configure(EntityTypeBuilder<ForgivenessBatchLoan> b)
    {
        b.HasKey(x => x.ForgivenessBatchLoanId);
        b.HasOne(x => x.Batch).WithMany(x => x.Loans).HasForeignKey(x => x.ForgivenessBatchId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.NoAction);
        b.Property(x => x.BalanceAtSave).Money();
        b.Property(x => x.PlannedAmount).Money();
        b.Property(x => x.Status).Code(10);
        b.CheckIn(nameof(ForgivenessBatchLoan.Status), ForgivenessBatchLoanStatuses.All);
        b.Property(x => x.SkipReason).HasMaxLength(200);
        b.Property(x => x.Note).HasMaxLength(200);
        b.Check("PlannedAmount", "[PlannedAmount] >= 0");
        b.HasIndex(x => new { x.ForgivenessBatchId, x.LoanId }).IsUnique(); // a loan is on a batch once
        b.HasIndex(x => x.LoanId);
    }
}
