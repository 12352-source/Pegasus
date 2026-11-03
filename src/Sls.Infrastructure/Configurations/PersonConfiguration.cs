using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(EntityTypeBuilder<Person> b)
    {
        b.HasKey(p => p.PersonId);
        b.Property(p => p.AccountNumber).Code(10, fixedLength: true);
        b.HasIndex(p => p.AccountNumber).IsUnique();
        b.Check("AccountNumber", ModelBuilderExtensions.AllDigits("AccountNumber", 10));

        b.Property(p => p.FirstName).HasMaxLength(50);
        b.Property(p => p.MiddleInitial).HasMaxLength(1).IsFixedLength();
        b.Property(p => p.LastName).HasMaxLength(50);
        b.Property(p => p.GenerationCode).Code(1, fixedLength: true);
        b.HasIndex(p => new { p.LastName, p.FirstName });

        b.Property(p => p.Ssn).Encrypted();
        b.Property(p => p.DriverLicenseNumber).Encrypted();
        b.Property(p => p.SsnHmac).HasMaxLength(32);
        b.HasIndex(p => p.SsnHmac).IsUnique().HasFilter("[SsnHmac] IS NOT NULL");
        b.Property(p => p.SsnLast4).Code(4, fixedLength: true);
        b.HasIndex(p => p.SsnLast4);

        b.Property(p => p.DriverLicenseState).Code(2, fixedLength: true);
        b.Property(p => p.Email).HasMaxLength(254);

        b.Property(p => p.IdentityTheftStatus).Code(10).HasDefaultValue(IdentityTheftStatuses.None);
        b.CheckIn(nameof(Person.IdentityTheftStatus), IdentityTheftStatuses.All);
        b.HasOne<AppUser>().WithMany().HasForeignKey(p => p.IdentityTheftDecidedByUserId);
    }
}

public class PersonAddressConfiguration : IEntityTypeConfiguration<PersonAddress>
{
    public void Configure(EntityTypeBuilder<PersonAddress> b)
    {
        b.HasKey(a => a.PersonAddressId);
        b.HasOne(a => a.Person).WithMany(p => p.Addresses).HasForeignKey(a => a.PersonId);

        b.Property(a => a.AddressType).Code(10);
        b.CheckIn(nameof(PersonAddress.AddressType), AddressTypes.All);
        b.Property(a => a.CountryCode).Code(2, fixedLength: true);
        b.Property(a => a.AddressLine1).HasMaxLength(100);
        b.Property(a => a.AddressLine2).HasMaxLength(100);
        b.Property(a => a.AddressLine3).HasMaxLength(100);
        b.Property(a => a.City).HasMaxLength(60);
        b.Property(a => a.StateProvince).HasMaxLength(60);
        b.Property(a => a.PostalCode).HasMaxLength(20);
        b.Property(a => a.ReturnedMailCode).Code(10).HasDefaultValue(ReturnedMailCodes.None);
        b.CheckIn(nameof(PersonAddress.ReturnedMailCode), ReturnedMailCodes.All);

        b.HasIndex(a => a.PersonId, "UX_PersonAddress_OnePrimary").IsUnique().HasFilter("[IsPrimary] = 1");
    }
}

public class PersonPhoneConfiguration : IEntityTypeConfiguration<PersonPhone>
{
    public void Configure(EntityTypeBuilder<PersonPhone> b)
    {
        b.HasKey(p => p.PersonPhoneId);
        b.HasOne(p => p.Person).WithMany(p => p.Phones).HasForeignKey(p => p.PersonId);

        b.Property(p => p.PhoneNumber).Code(20);
        b.Property(p => p.PhoneType).Code(1, fixedLength: true);
        b.CheckIn(nameof(PersonPhone.PhoneType), PhoneTypes.All);

        b.HasIndex(p => p.PersonId, "UX_PersonPhone_OnePrimary").IsUnique().HasFilter("[IsPrimary] = 1");
    }
}

public class PersonNoteConfiguration : IEntityTypeConfiguration<PersonNote>
{
    public void Configure(EntityTypeBuilder<PersonNote> b)
    {
        b.HasKey(n => n.PersonNoteId);
        b.HasOne(n => n.Person).WithMany().HasForeignKey(n => n.PersonId);
        b.HasOne(n => n.Loan).WithMany().HasForeignKey(n => n.LoanId);
        b.Property(n => n.NoteText).HasMaxLength(PersonNote.MaxLength);
    }
}
