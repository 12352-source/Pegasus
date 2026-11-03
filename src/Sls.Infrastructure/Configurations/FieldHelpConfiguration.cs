using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class FieldHelpConfiguration : IEntityTypeConfiguration<FieldHelp>
{
    public void Configure(EntityTypeBuilder<FieldHelp> b)
    {
        b.ToTable("FieldHelp");
        b.HasKey(h => new { h.EntityName, h.FieldName });
        b.Property(h => h.EntityName).Code(50);
        b.Property(h => h.FieldName).Code(50);
        b.Property(h => h.HelpText).HasMaxLength(FieldHelp.MaxLength);
    }
}
