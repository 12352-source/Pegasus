using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Sls.Infrastructure;

public sealed class SecurityOptions
{
    public const string Section = "Security";

    /// <summary>Base64, at least 32 bytes. Never change it once people are loaded.</summary>
    public string? SsnHmacKey { get; set; }
}

/// <summary>
/// The one-way SSN fingerprint stored in Person.SsnHmac: HMAC-SHA256 over the 9-digit SSN (the same
/// method as HELMS-Modern). Finding a person by SSN compares fingerprints, so no SSN is decrypted.
/// The key is a secret (docs/03-security-and-permissions.md); without it the hash can't be guessed.
/// </summary>
public interface ISsnHasher
{
    byte[] Hash(string ssn);
}

public sealed class SsnHasher(IOptions<SecurityOptions> options) : ISsnHasher
{
    private readonly Lazy<byte[]> _key = new(() => ReadKey(options.Value.SsnHmacKey));

    public byte[] Hash(string ssn)
    {
        if (ssn is not { Length: 9 } || !ssn.All(char.IsAsciiDigit)) throw new ArgumentException("An SSN is 9 digits.", nameof(ssn));
        return HMACSHA256.HashData(_key.Value, Encoding.ASCII.GetBytes(ssn));
    }

    private static byte[] ReadKey(string? base64)
    {
        const string Help = "Security:SsnHmacKey isn't set. In development run: "
            + "dotnet user-secrets set Security:SsnHmacKey <key> --project src/Sls.Api (see README).";
        if (string.IsNullOrWhiteSpace(base64)) throw new InvalidOperationException(Help);
        byte[] key;
        try { key = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new InvalidOperationException("Security:SsnHmacKey must be base64. " + Help); }
        if (key.Length < 32) throw new InvalidOperationException("Security:SsnHmacKey must be at least 32 bytes.");
        return key;
    }
}

/// <summary>API keys for systems that call the Loan Load API. Only their SHA-256 is stored.</summary>
public static class ApiKeys
{
    public const string HeaderName = "X-Api-Key";
    private const string Prefix = "sls_";

    /// <summary>A new random key: "sls_" + 43 characters (32 random bytes).</summary>
    public static string Generate() =>
        Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Keys are long and random, so a plain SHA-256 is enough to make the stored copy useless.</summary>
    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    public static string DisplayPrefix(string key) => key.Length > 10 ? key[..10] : key;
}
