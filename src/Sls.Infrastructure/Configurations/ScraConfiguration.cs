using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class ScraCheckConfiguration : IEntityTypeConfiguration<ScraCheck>
{
    public void Configure(EntityTypeBuilder<ScraCheck> b)
    {
        b.HasKey(c => c.ScraCheckId);
        b.Property(c => c.Status).Code(10);
        b.CheckIn(nameof(ScraCheck.Status), ScraCheckStatuses.All);
    }
}

public class ScraCheckPersonConfiguration : IEntityTypeConfiguration<ScraCheckPerson>
{
    public void Configure(EntityTypeBuilder<ScraCheckPerson> b)
    {
        b.HasKey(p => p.ScraCheckPersonId);
        b.HasOne(p => p.ScraCheck).WithMany(c => c.People).HasForeignKey(p => p.ScraCheckId);
        b.HasOne(p => p.Person).WithMany().HasForeignKey(p => p.PersonId);
        b.HasIndex(p => new { p.ScraCheckId, p.PersonId }).IsUnique();
        b.HasIndex(p => p.CustomerRecordId).IsUnique();
        b.HasIndex(p => p.PersonId);

        b.Property(p => p.CustomerRecordId).Code(28);
        b.Property(p => p.Outcome).Code(10);
        b.CheckIn(nameof(ScraCheckPerson.Outcome), ScraOutcomes.All, nullable: true);
        foreach (var flag in new[] { nameof(ScraCheckPerson.ActiveDuty), nameof(ScraCheckPerson.LeftActiveDuty), nameof(ScraCheckPerson.FutureCallUp),
                     nameof(ScraCheckPerson.MatchCode), nameof(ScraCheckPerson.ErrorCode) })
            b.Property<string?>(flag).HasColumnType("char(1)").IsUnicode(false);
        b.Property(p => p.ServiceComponent).Code(2);
        b.Property(p => p.CallUpServiceComponent).Code(2);
        b.Property(p => p.CertificateId).Code(15);
        b.Check("Returned", "[Outcome] IS NULL OR [ReturnedAtUtc] IS NOT NULL");
    }
}
