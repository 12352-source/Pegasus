using Sls.Application.Security;
using Sls.Infrastructure;
using Sls.Domain;

namespace Sls.Application.Servicing;

/// <summary>
/// Putting a loan on ACH and taking it off (Q-13), shared by the Loans page and billing groups (Q-96), so the rate
/// discount is always taken off and put back the same way.
/// </summary>
internal static class LoanAch
{
    /// <summary>What changes on the loan, allowed for the save once the user may change the payment method and bank details.</summary>
    public static readonly FieldKey[] RateFields =
    [
        new(nameof(Loan), nameof(Loan.CurrentInterestRate)), new(nameof(Loan), nameof(Loan.AchRateDiscountApplied)), new(nameof(Loan), nameof(Loan.AchAccountType)),
    ];

    /// <summary>A billing group sets these on its loans (plus the rate fields), whatever the user can edit on the loan.</summary>
    public static readonly FieldKey[] GroupCopiedFields =
    [
        .. RateFields,
        new(nameof(Loan), nameof(Loan.PaymentMethod)), new(nameof(Loan), nameof(Loan.AchRoutingNumber)), new(nameof(Loan), nameof(Loan.AchAccountNumber)),
    ];

    /// <summary>The first time, the lender's discount comes off the rate and the loan remembers how much. Already on ACH: just the new details.</summary>
    public static void SignUp(SlsDbContext db, DateOnly date, Loan loan, decimal lenderDiscount, string routingNumber, byte[] encryptedAccount, string accountType = BankAccountTypes.Checking)
    {
        if (loan.PaymentMethod != PaymentMethods.Ach)
        {
            var newRate = Math.Max(0m, loan.CurrentInterestRate - lenderDiscount);
            loan.AchRateDiscountApplied = loan.CurrentInterestRate - newRate; // never below 0%
            loan.CurrentInterestRate = newRate;
            loan.PaymentMethod = PaymentMethods.Ach;
            LoanTimeline.Add(db, loan, date, LoanEventTypes.AchBegan,
                loan.AchRateDiscountApplied > 0 ? $"Put on ACH; the {loan.AchRateDiscountApplied:0.######}% rate discount was taken off (rate now {loan.CurrentInterestRate:0.######}%)" : "Put on ACH");
        }
        loan.AchRoutingNumber = routingNumber;
        loan.AchAccountNumber = encryptedAccount;
        loan.AchAccountType = accountType;
    }

    /// <summary>Paper billing, bank details removed, the discount put back.</summary>
    public static void Leave(SlsDbContext db, DateOnly date, Loan loan)
    {
        if (loan.PaymentMethod != PaymentMethods.Ach) return;
        var discount = loan.AchRateDiscountApplied;
        loan.CurrentInterestRate += loan.AchRateDiscountApplied;
        loan.AchRateDiscountApplied = 0;
        loan.PaymentMethod = PaymentMethods.PaperBill;
        loan.AchRoutingNumber = null;
        loan.AchAccountNumber = null;
        loan.AchAccountType = BankAccountTypes.Checking;
        LoanTimeline.Add(db, loan, date, LoanEventTypes.AchEnded,
            discount > 0 ? $"Left ACH; the {discount:0.######}% rate discount was put back (rate now {loan.CurrentInterestRate:0.######}%)" : "Left ACH");
    }
}
