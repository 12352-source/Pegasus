using Sls.Domain;

namespace Sls.Domain.Tests;

public class NumberFormatTests
{
    // The first values listed in docs/02-data-model.md, "Number assignment".
    [Theory]
    [InlineData(1, "0000000018")]
    [InlineData(2, "0000000026")]
    [InlineData(3, "0000000034")]
    public void Account_numbers_are_ten_digits_with_check_digit(long counter, string expected) =>
        Assert.Equal(expected, AccountNumbers.FromCounter(counter));

    [Theory]
    [InlineData(1, "00000018")]
    [InlineData(2, "00000026")]
    [InlineData(3, "00000034")]
    public void Loan_numbers_are_eight_digits_with_check_digit(long counter, string expected) =>
        Assert.Equal(expected, LoanNumbers.FromCounter(counter));

    [Fact]
    public void Known_luhn_number_is_valid() => Assert.True(Luhn.IsValid("79927398713"));

    [Theory]
    [InlineData("0000000019")] // last digit mistyped
    [InlineData("0000000081")] // last two digits swapped
    [InlineData("0000001018")] // a middle digit mistyped
    [InlineData("000000001")]  // check digit missing (wrong length still fails the check)
    [InlineData("00000000A8")] // not all digits
    public void Typos_are_caught(string typed) => Assert.False(Luhn.IsValid(typed));

    [Fact]
    public void Every_generated_number_is_valid()
    {
        for (long n = 1; n <= 2_000; n++)
        {
            Assert.True(Luhn.IsValid(AccountNumbers.FromCounter(n)));
            Assert.True(Luhn.IsValid(LoanNumbers.FromCounter(n)));
        }
    }

    [Fact]
    public void Counters_outside_the_range_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AccountNumbers.FromCounter(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccountNumbers.FromCounter(AccountNumbers.MaxCounter + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LoanNumbers.FromCounter(LoanNumbers.MaxCounter + 1));
    }
}
