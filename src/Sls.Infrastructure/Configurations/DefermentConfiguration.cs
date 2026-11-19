using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class DefermentTypeConfiguration : IEntityTypeConfiguration<DefermentType>
{
    public void Configure(EntityTypeBuilder<DefermentType> b)
    {
        b.HasKey(t => t.DefermentTypeCode);
        b.Property(t => t.DefermentTypeCode).Code(10);
        b.Property(t => t.Description).HasMaxLength(100);
        b.Check("PendingTermsDaysBefore", "[PendingTermsDaysBefore] BETWEEN 0 AND 365");
    }
}

public class LoanProgramDefermentTypeConfiguration : IEntityTypeConfiguration<LoanProgramDefermentType>
{
    public void Configure(EntityTypeBuilder<LoanProgramDefermentType> b)
    {
        b.HasKey(a => new { a.LoanTypeCode, a.DefermentTypeCode });
        b.Property(a => a.LoanTypeCode).Code(10);
        b.Property(a => a.DefermentTypeCode).Code(10);
        b.HasOne(a => a.Program).WithMany(p => p.AllowedDefermentTypes).HasForeignKey(a => a.LoanTypeCode);
        b.HasOne(a => a.DefermentType).WithMany().HasForeignKey(a => a.DefermentTypeCode);
    }
}

public class LoanDefermentConfiguration : IEntityTypeConfiguration<LoanDeferment>
{
    public void Configure(EntityTypeBuilder<LoanDeferment> b)
    {
        b.HasKey(d => d.LoanDefermentId);
        b.HasOne(d => d.Loan).WithMany(l => l.Deferments).HasForeignKey(d => d.LoanId);
        b.HasOne(d => d.DefermentType).WithMany().HasForeignKey(d => d.DefermentTypeCode);
        b.Property(d => d.DefermentTypeCode).Code(10);
        b.Property(d => d.Status).Code(10);
        b.CheckIn(nameof(LoanDeferment.Status), DefermentStatuses.All);
        b.Property(d => d.Note).HasMaxLength(2000);
        b.Property(d => d.PriorPartialPaymentAmount).Money();
        b.Property(d => d.LateFeesWaived).Money();
        b.Property(d => d.PriorTermCounts).HasMaxLength(500);
        b.Check("DefermentDates", "[ExpectedEndDate] >= [StartDate] AND ([EndDate] IS NULL OR [EndDate] >= [StartDate])");
        b.HasIndex(d => d.LoanId);
        // At most one open deferment per loan. (Filtered index: use sqlcmd -I.)
        b.HasIndex(d => d.LoanId).IsUnique().HasFilter("[Status] = 'OPEN'").HasDatabaseName("UX_LoanDeferment_OneOpen");
    }
}

public class LoanEventConfiguration : IEntityTypeConfiguration<LoanEvent>
{
    public void Configure(EntityTypeBuilder<LoanEvent> b)
    {
        b.HasKey(e => e.LoanEventId);
        b.HasOne(e => e.Loan).WithMany().HasForeignKey(e => e.LoanId);
        b.HasOne(e => e.LoanDeferment).WithMany().HasForeignKey(e => e.LoanDefermentId).OnDelete(DeleteBehavior.NoAction);
        b.Property(e => e.EventType).Code(20);
        b.CheckIn(nameof(LoanEvent.EventType), LoanEventTypes.All);
        b.Property(e => e.Summary).HasMaxLength(200);
        b.Property(e => e.Details).HasMaxLength(2000);
        // The Timeline reads one loan's events newest first.
        b.HasIndex(e => new { e.LoanId, e.EventDate, e.LoanEventId });
    }
}
