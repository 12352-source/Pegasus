using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class LenderConfiguration : IEntityTypeConfiguration<Lender>
{
    public void Configure(EntityTypeBuilder<Lender> b)
    {
        b.HasKey(l => l.LenderId);
        b.Property(l => l.LenderCode).Code(10);
        b.HasIndex(l => l.LenderCode).IsUnique();
        b.Property(l => l.LenderName).HasMaxLength(100);

        b.Property(l => l.CountryCode).Code(2, fixedLength: true);
        b.Property(l => l.AddressLine1).HasMaxLength(100);
        b.Property(l => l.AddressLine2).HasMaxLength(100);
        b.Property(l => l.AddressLine3).HasMaxLength(100);
        b.Property(l => l.City).HasMaxLength(60);
        b.Property(l => l.StateProvince).HasMaxLength(60);
        b.Property(l => l.PostalCode).HasMaxLength(20);

        b.Property(l => l.StaffContactPhone).Code(20);
        b.Property(l => l.BorrowerCallCenterPhone).Code(20);
        b.Property(l => l.AchRoutingNumber).Code(9, fixedLength: true);
        b.Property(l => l.AchAccountNumber).Encrypted();
        b.Property(l => l.AchRateDiscount).Rate();
        b.Check("AchRateDiscount", "[AchRateDiscount] >= 0");

        b.Property(l => l.Metro2EquifaxProgramId).Code(10);
        b.Property(l => l.Metro2ExperianProgramId).Code(5);
        b.Property(l => l.Metro2TransUnionProgramId).Code(10);
        b.Property(l => l.Metro2InnovisProgramId).Code(10);
        b.Property(l => l.Metro2ReporterName).HasMaxLength(40);
        b.Property(l => l.Metro2ReporterAddress).HasMaxLength(96);
        b.Property(l => l.Metro2ReporterPhone).Code(10, fixedLength: true);
        b.Property(l => l.Metro2IdentificationNumber).Code(20);

        b.Property(l => l.AchImmediateDestination).Code(9, fixedLength: true);
        b.Property(l => l.AchImmediateDestinationName).Code(23);
        b.Property(l => l.AchImmediateOrigin).Code(10);
        b.Property(l => l.AchImmediateOriginName).Code(23);
        b.Property(l => l.AchOriginatingDfiId).Code(8, fixedLength: true);
        b.Property(l => l.AchCompanyName).Code(16);
        b.Property(l => l.AchCompanyId).Code(10);
        b.Property(l => l.AchCompanyEntryDescription).Code(10);
        b.Property(l => l.AchCompanyDiscretionaryData).Code(20);
        b.Property(l => l.AchServiceClassCode).Code(3, fixedLength: true).HasDefaultValue(AchServiceClasses.DebitsOnly);
        b.CheckIn(nameof(Lender.AchServiceClassCode), AchServiceClasses.All);
        b.Property(l => l.AchStandardEntryClass).Code(3, fixedLength: true).HasDefaultValue(AchEntryClasses.Ppd);
        b.CheckIn(nameof(Lender.AchStandardEntryClass), AchEntryClasses.All);
        b.Property(l => l.AchPrenoteWaitDays).HasDefaultValue(NachaRules.MinimumPrenoteWaitDays);
        b.Check(nameof(Lender.AchPrenoteWaitDays),
            $"[AchPrenoteWaitDays] BETWEEN {NachaRules.MinimumPrenoteWaitDays} AND {NachaRules.MaximumPrenoteWaitDays}");

        // Q-97: what monthly bills print about the lender.
        b.Property(l => l.PaymentCountryCode).Code(2, fixedLength: true).HasDefaultValue("US");
        b.Property(l => l.PaymentAddressLine1).HasMaxLength(100);
        b.Property(l => l.PaymentAddressLine2).HasMaxLength(100);
        b.Property(l => l.PaymentAddressLine3).HasMaxLength(100);
        b.Property(l => l.PaymentCity).HasMaxLength(60);
        b.Property(l => l.PaymentStateProvince).HasMaxLength(60);
        b.Property(l => l.PaymentPostalCode).HasMaxLength(20);
        b.Property(l => l.Website).HasMaxLength(200);
        b.Property(l => l.BillReferenceCode).HasMaxLength(30);
        b.Property(l => l.BillTemplateCode).Code(20);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(l => l.BillTemplateCode);
        b.Property(l => l.DisclosureTemplateCode).Code(20);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(l => l.DisclosureTemplateCode);
    }
}
