using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class RepaymentDisclosureConfiguration : IEntityTypeConfiguration<RepaymentDisclosure>
{
    public void Configure(EntityTypeBuilder<RepaymentDisclosure> b)
    {
        b.HasKey(d => d.RepaymentDisclosureId);
        b.Ignore(d => d.DocumentId);
        b.HasOne(d => d.Person).WithMany().HasForeignKey(d => d.PersonId);
        b.HasOne(d => d.Lender).WithMany().HasForeignKey(d => d.LenderId);
        b.HasOne(d => d.BillingGroup).WithMany().HasForeignKey(d => d.BillingGroupId);
        b.HasOne(d => d.PersonAddress).WithMany().HasForeignKey(d => d.PersonAddressId);
        b.HasOne<Loan>().WithMany().HasForeignKey(d => d.RequestedLoanId);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(d => d.TemplateCode);

        b.Property(d => d.Reason).Code(10);
        b.CheckIn(nameof(RepaymentDisclosure.Reason), DisclosureReasons.All);
        b.Property(d => d.Status).Code(10);
        b.CheckIn(nameof(RepaymentDisclosure.Status), DisclosurePrintStatuses.All);
        b.Property(d => d.HeldReason).HasMaxLength(200);
        b.Property(d => d.TemplateCode).Code(20);
        foreach (var money in new[] { nameof(RepaymentDisclosure.AmountPaidToBorrower), nameof(RepaymentDisclosure.InitialFinanceCharges),
                     nameof(RepaymentDisclosure.AmountFinanced), nameof(RepaymentDisclosure.FinanceCharge), nameof(RepaymentDisclosure.TotalOfPayments) })
            b.Property(money).HasPrecision(19, 2);
        b.Property(d => d.AnnualPercentageRate).Rate();
        // A requested disclosure is made by the next run; every other one has its date and PDF.
        b.Check("Made", "[Status] = 'REQUESTED' OR ([DisclosureDate] IS NOT NULL AND [PdfContent] IS NOT NULL)");
        b.Check("Requested", "[Reason] <> 'REQUEST' OR [RequestedLoanId] IS NOT NULL");
        b.HasIndex(d => new { d.Status, d.DisclosureDate });
        b.HasIndex(d => d.PersonId);
    }
}

public class RepaymentDisclosureLoanConfiguration : IEntityTypeConfiguration<RepaymentDisclosureLoan>
{
    public void Configure(EntityTypeBuilder<RepaymentDisclosureLoan> b)
    {
        b.HasKey(l => l.RepaymentDisclosureLoanId);
        b.HasOne(l => l.RepaymentDisclosure).WithMany(d => d.Loans).HasForeignKey(l => l.RepaymentDisclosureId);
        b.HasOne(l => l.Loan).WithMany().HasForeignKey(l => l.LoanId);
        b.HasIndex(l => new { l.RepaymentDisclosureId, l.LoanId }).IsUnique();
        b.HasIndex(l => l.LoanId);
        b.Check("Sequence", $"[Sequence] BETWEEN 1 AND {DisclosureRules.MaxLoans}");
        foreach (var money in new[] { nameof(RepaymentDisclosureLoan.PrincipalBalance), nameof(RepaymentDisclosureLoan.InterestAndFees),
                     nameof(RepaymentDisclosureLoan.AmountPastDue), nameof(RepaymentDisclosureLoan.TotalDue), nameof(RepaymentDisclosureLoan.AmountFinanced),
                     nameof(RepaymentDisclosureLoan.FinanceCharge), nameof(RepaymentDisclosureLoan.TotalOfPayments) })
            b.Property(money).HasPrecision(19, 2);
        b.Property(l => l.InterestRate).Rate();
        b.Property(l => l.AnnualPercentageRate).Rate();
    }
}
