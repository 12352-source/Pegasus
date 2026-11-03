using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class EmailServerSettingConfiguration : IEntityTypeConfiguration<EmailServerSetting>
{
    public void Configure(EntityTypeBuilder<EmailServerSetting> b)
    {
        b.HasKey(e => e.EmailServerSettingId);
        b.Property(e => e.EmailServerSettingId).ValueGeneratedNever();
        b.Check("SingleRow", $"[EmailServerSettingId] = {EmailServerSetting.SingletonId}");

        b.Property(e => e.SmtpHost).HasMaxLength(255);
        b.Property(e => e.Username).HasMaxLength(255);
        b.Property(e => e.PasswordSecretName).HasMaxLength(200);
        b.Property(e => e.PasswordEncrypted).Encrypted();
        b.Property(e => e.FromAddress).HasMaxLength(254);
        b.Property(e => e.FromDisplayName).HasMaxLength(100);
        b.Property(e => e.ReplyToAddress).HasMaxLength(254);
    }
}

public class CorrespondenceTemplateConfiguration : IEntityTypeConfiguration<CorrespondenceTemplate>
{
    public void Configure(EntityTypeBuilder<CorrespondenceTemplate> b)
    {
        b.HasKey(t => t.TemplateCode);
        b.Property(t => t.TemplateCode).Code(20);
        b.Property(t => t.Channel).Code(1, fixedLength: true);
        b.CheckIn(nameof(CorrespondenceTemplate.Channel), CorrespondenceChannels.All);
        b.Property(t => t.Description).HasMaxLength(200);
        b.Property(t => t.Subject).HasMaxLength(200);
        b.Property(t => t.PdfFileName).HasMaxLength(200);
        b.Check("EmailBody", "[Channel] <> 'E' OR ([Subject] IS NOT NULL AND [Body] IS NOT NULL)");
    }
}

public class GeneratedLetterConfiguration : IEntityTypeConfiguration<GeneratedLetter>
{
    public void Configure(EntityTypeBuilder<GeneratedLetter> b)
    {
        b.HasKey(g => g.GeneratedLetterId);
        b.HasOne(g => g.Loan).WithMany().HasForeignKey(g => g.LoanId);
        b.HasOne(g => g.Person).WithMany().HasForeignKey(g => g.PersonId);
        b.HasOne(g => g.Template).WithMany().HasForeignKey(g => g.TemplateCode);
        b.HasOne(g => g.DelinquencyAction).WithMany().HasForeignKey(g => g.LoanDelinquencyActionId);
        b.HasOne(g => g.PersonAddress).WithMany().HasForeignKey(g => g.PersonAddressId);

        b.Property(g => g.TemplateCode).Code(20);
        b.Property(g => g.PrintStatus).Code(10);
        b.CheckIn(nameof(GeneratedLetter.PrintStatus), PrintStatuses.All);
        b.HasIndex(g => g.PrintStatus);
    }
}
