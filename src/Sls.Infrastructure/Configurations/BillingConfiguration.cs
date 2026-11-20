using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sls.Domain;

namespace Sls.Infrastructure.Configurations;

public class BillingGroupConfiguration : IEntityTypeConfiguration<BillingGroup>
{
    public void Configure(EntityTypeBuilder<BillingGroup> b)
    {
        b.HasKey(g => g.BillingGroupId);
        b.HasOne(g => g.Person).WithMany().HasForeignKey(g => g.PersonId);
        b.HasOne(g => g.Lender).WithMany().HasForeignKey(g => g.LenderId);
        b.HasIndex(g => new { g.PersonId, g.GroupNumber }).IsUnique(); // Q-106: the borrower's own group number
        b.Check("GroupNumber", "[GroupNumber] BETWEEN 50 AND 99");
        b.Check("PaymentDueDay", "[PaymentDueDay] BETWEEN 1 AND 28");
        b.Property(g => g.PaymentMethod).Code(1, fixedLength: true);
        b.CheckIn(nameof(BillingGroup.PaymentMethod), PaymentMethods.All);
        b.Property(g => g.AchRoutingNumber).Code(9, fixedLength: true);
        b.Property(g => g.AchAccountNumber).Encrypted();
        b.Property(g => g.AchAccountType).Code(1, fixedLength: true).HasDefaultValue(BankAccountTypes.Checking);
        b.CheckIn(nameof(BillingGroup.AchAccountType), BankAccountTypes.All);
        b.Check("AchDetails", "[PaymentMethod] <> 'A' OR ([AchRoutingNumber] IS NOT NULL AND [AchAccountNumber] IS NOT NULL)");
        b.Property(g => g.Description).HasMaxLength(100);
    }
}

public class GroupPaymentConfiguration : IEntityTypeConfiguration<GroupPayment>
{
    public void Configure(EntityTypeBuilder<GroupPayment> b)
    {
        b.HasKey(p => p.GroupPaymentId);
        b.HasOne(p => p.BillingGroup).WithMany().HasForeignKey(p => p.BillingGroupId);
        b.HasIndex(p => new { p.BillingGroupId, p.EffectiveDate });
        b.Property(p => p.TotalAmount).Money();
        b.Check("TotalAmount", "[TotalAmount] > 0");
        b.Property(p => p.PaymentSource).Code(1, fixedLength: true);
        b.Property(p => p.AchReturnCode).Code(3, fixedLength: true);
        b.CheckIn(nameof(GroupPayment.PaymentSource), PaymentSources.All);
        b.Property(p => p.ApplicationCode).Code(10);
        b.HasOne<PaymentApplicationCode>().WithMany().HasForeignKey(p => p.ApplicationCode);
    }
}

public class BillingStatementConfiguration : IEntityTypeConfiguration<BillingStatement>
{
    public void Configure(EntityTypeBuilder<BillingStatement> b)
    {
        b.HasKey(s => s.BillingStatementId);
        b.HasOne(s => s.Person).WithMany().HasForeignKey(s => s.PersonId);
        b.HasOne(s => s.Lender).WithMany().HasForeignKey(s => s.LenderId);
        b.HasOne(s => s.BillingGroup).WithMany().HasForeignKey(s => s.BillingGroupId);
        b.HasOne(s => s.PersonAddress).WithMany().HasForeignKey(s => s.PersonAddressId);
        b.HasOne(s => s.BillMessage).WithMany().HasForeignKey(s => s.BillMessageId);
        b.HasOne<CorrespondenceTemplate>().WithMany().HasForeignKey(s => s.TemplateCode);
        b.HasOne<BillingStatement>().WithMany().HasForeignKey(s => s.ReplacesBillingStatementId);

        b.Property(s => s.BillType).Code(1, fixedLength: true);
        b.CheckIn(nameof(BillingStatement.BillType), BillTypes.All);
        foreach (var money in new[] { nameof(BillingStatement.AmountPastDue), nameof(BillingStatement.CurrentDue), nameof(BillingStatement.LateFeesDue),
                     nameof(BillingStatement.TotalDue), nameof(BillingStatement.PaymentsReceived), nameof(BillingStatement.PrincipalPaid),
                     nameof(BillingStatement.InterestPaid), nameof(BillingStatement.FeesPaid) })
            b.Property(money).HasPrecision(19, 2);
        b.Check("TotalDue", "[TotalDue] = [AmountPastDue] + [CurrentDue] + [LateFeesDue]");
        b.Property(s => s.TemplateCode).Code(20);
        b.Property(s => s.PrintStatus).Code(10);
        b.CheckIn(nameof(BillingStatement.PrintStatus), BillPrintStatuses.All);
        b.Property(s => s.HeldReason).HasMaxLength(200);
        b.HasIndex(s => new { s.PrintStatus, s.BilledDate });
        b.HasIndex(s => new { s.PersonId, s.BilledDate });
    }
}

public class BillingStatementLoanConfiguration : IEntityTypeConfiguration<BillingStatementLoan>
{
    public void Configure(EntityTypeBuilder<BillingStatementLoan> b)
    {
        b.HasKey(l => l.BillingStatementLoanId);
        b.HasOne(l => l.BillingStatement).WithMany(s => s.Loans).HasForeignKey(l => l.BillingStatementId);
        b.HasOne(l => l.Loan).WithMany().HasForeignKey(l => l.LoanId);
        // A loan is billed once per due date (Q-97). A replaced bill's rows have no due date, so the re-made bill takes its place.
        b.HasIndex(l => new { l.LoanId, l.DueDate }).IsUnique().HasFilter("[DueDate] IS NOT NULL");
        b.Check("Sequence", $"[Sequence] BETWEEN 1 AND {BillRules.MaxLoans}");
        foreach (var money in new[] { nameof(BillingStatementLoan.Installment), nameof(BillingStatementLoan.AmountPastDue), nameof(BillingStatementLoan.CurrentDue),
                     nameof(BillingStatementLoan.LateFeesDue), nameof(BillingStatementLoan.TotalDue), nameof(BillingStatementLoan.PrincipalBalance),
                     nameof(BillingStatementLoan.InterestAccrued), nameof(BillingStatementLoan.PaymentsReceived), nameof(BillingStatementLoan.PrincipalPaid),
                     nameof(BillingStatementLoan.InterestPaid), nameof(BillingStatementLoan.FeesPaid) })
            b.Property(money).HasPrecision(19, 2);
        b.Property(l => l.InterestRate).Rate();
    }
}

public class BillMessageConfiguration : IEntityTypeConfiguration<BillMessage>
{
    public void Configure(EntityTypeBuilder<BillMessage> b)
    {
        b.HasKey(m => m.BillMessageId);
        b.HasOne(m => m.Lender).WithMany().HasForeignKey(m => m.LenderId);
        b.Property(m => m.LoanTypeCode).Code(10);
        b.HasOne<LoanProgram>().WithMany().HasForeignKey(m => m.LoanTypeCode).HasPrincipalKey(p => p.LoanTypeCode);
        b.Property(m => m.Title).HasMaxLength(100);
        b.Property(m => m.Body).HasMaxLength(1000);
        b.Check("Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
        b.HasIndex(m => new { m.LenderId, m.StartDate });
    }
}
