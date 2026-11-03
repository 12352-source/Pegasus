namespace Sls.Domain;

/// <summary>
/// Luhn (mod 10) check digit, the same scheme credit card numbers use. It catches any single
/// mistyped digit and most swaps of two neighbouring digits.
/// </summary>
public static class Luhn
{
    public static int CheckDigit(string digits)
    {
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit))
            throw new ArgumentException("Digits only.", nameof(digits));

        var sum = 0;
        var doubleIt = true; // the digit next to the check digit is doubled, then every other one
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            doubleIt = !doubleIt;
        }
        return (10 - sum % 10) % 10;
    }

    public static string Append(string digits) => digits + CheckDigit(digits);

    public static bool IsValid(string number) =>
        number.Length >= 2
        && number.All(char.IsAsciiDigit)
        && CheckDigit(number[..^1]) == number[^1] - '0';
}

/// <summary>
/// Account and loan number formats (docs/02-data-model.md, "Number assignment"):
/// a zero-padded counter from a database sequence plus a Luhn check digit.
/// </summary>
public static class AccountNumbers
{
    public const int CounterDigits = 9;
    public const long MaxCounter = 999_999_999;

    /// <summary>Counter 1 → "0000000018".</summary>
    public static string FromCounter(long counter) => Format(counter, CounterDigits, MaxCounter);

    internal static string Format(long counter, int digits, long max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(counter, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(counter, max);
        return Luhn.Append(counter.ToString($"D{digits}"));
    }
}

public static class LoanNumbers
{
    public const int CounterDigits = 7;
    public const long MaxCounter = 9_999_999;

    /// <summary>Counter 1 → "00000018".</summary>
    public static string FromCounter(long counter) => AccountNumbers.Format(counter, CounterDigits, MaxCounter);
}
