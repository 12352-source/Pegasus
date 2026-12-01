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

public class JobRunConfiguration : IEntityTypeConfiguration<JobRun>
{
    public void Configure(EntityTypeBuilder<JobRun> b)
    {
        b.HasKey(x => x.JobRunId);
        b.Property(x => x.JobName).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.Target).HasMaxLength(4).IsUnicode(false);
        b.CheckIn(nameof(JobRun.Target), ["Test", "Dev"]);
        b.Property(x => x.SiteId).HasMaxLength(30).IsUnicode(false);
        b.Property(x => x.MachineName).HasMaxLength(60);
        b.Property(x => x.Severity).HasMaxLength(7).IsUnicode(false);
        b.CheckIn(nameof(JobRun.Severity), JobRunSeverities.All);
        b.Property(x => x.Summary).HasMaxLength(300);
        b.Property(x => x.ReviewNote).HasMaxLength(500);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.NoAction);
        // A review is a Warning or an Error that has been looked at: all three fields go together.
        b.Check("Review", "([ReviewedAtUtc] IS NULL AND [ReviewedByUserId] IS NULL AND [ReviewNote] IS NULL) OR ([ReviewedAtUtc] IS NOT NULL AND [ReviewedByUserId] IS NOT NULL AND [ReviewNote] IS NOT NULL)");
        b.HasIndex(x => x.StartedAtUtc);
        b.HasIndex(x => new { x.JobName, x.StartedAtUtc });
        b.HasIndex(x => new { x.Severity, x.ReviewedAtUtc });
    }
}

public class JobScheduleConfiguration : IEntityTypeConfiguration<JobSchedule>
{
    public void Configure(EntityTypeBuilder<JobSchedule> b)
    {
        b.HasKey(x => x.JobName);
        b.Property(x => x.JobName).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.ScheduleType).HasMaxLength(8).IsUnicode(false);
        b.CheckIn(nameof(JobSchedule.ScheduleType), JobScheduleTypes.All);
        b.Property(x => x.TimeOfDay).HasColumnType("time(0)");
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RunRequestedByUserId).OnDelete(DeleteBehavior.NoAction);
        // A daily job has a time of day and no interval; an interval job has 5 to 1440 minutes and no time of day.
        b.Check("When", "([ScheduleType] = 'DAILY' AND [TimeOfDay] IS NOT NULL AND [IntervalMinutes] IS NULL) OR ([ScheduleType] = 'INTERVAL' AND [TimeOfDay] IS NULL AND [IntervalMinutes] BETWEEN 5 AND 1440)");
        b.HasIndex(x => x.NextDueUtc);
    }
}

public class JobSchedulerStatusConfiguration : IEntityTypeConfiguration<JobSchedulerStatus>
{
    public void Configure(EntityTypeBuilder<JobSchedulerStatus> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.LastTickMachine).HasMaxLength(60);
        b.Check("OneRow", "[Id] = 1");
    }
}
