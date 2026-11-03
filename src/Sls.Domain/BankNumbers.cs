namespace Sls.Domain;

/// <summary>US bank (ACH) number checks.</summary>
public static class BankNumbers
{
    /// <summary>
    /// ABA routing number: 9 digits whose weighted sum (weights 3, 7, 1 repeating) is a
    /// multiple of 10. Catches any single mistyped digit.
    /// </summary>
    public static bool IsValidRoutingNumber(string? number)
    {
        if (number is not { Length: 9 } || !number.All(char.IsAsciiDigit)) return false;
        int[] weights = [3, 7, 1];
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (number[i] - '0') * weights[i % 3];
        return sum % 10 == 0;
    }

    /// <summary>US account numbers vary by bank: digits only, 4 to 17 long.</summary>
    public static bool IsValidAccountNumber(string? number) =>
        number is { Length: >= 4 and <= 17 } && number.All(char.IsAsciiDigit);
}
