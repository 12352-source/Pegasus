using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Sls.Infrastructure;

/// <summary>
/// Encrypts SSN, driver license and bank account numbers before they reach the database
/// (the [Sensitive] varbinary columns). Plain values must never be logged.
/// </summary>
public interface ISensitiveDataProtector
{
    byte[] Protect(string value);
    string Unprotect(byte[] data);
}

/// <summary>
/// Development implementation: ASP.NET Core Data Protection, with keys in the developer's user
/// profile. Phase 9 replaces this with AES-256 under a Google Cloud KMS key (docs/06-architecture.md);
/// development data encrypted here will not be readable there.
/// </summary>
public sealed class DataProtectionSensitiveDataProtector(IDataProtectionProvider provider) : ISensitiveDataProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Sls.SensitiveFields.v1");

    public byte[] Protect(string value) => _protector.Protect(Encoding.UTF8.GetBytes(value));

    public string Unprotect(byte[] data) => Encoding.UTF8.GetString(_protector.Unprotect(data));
}

public static class Masking
{
    /// <summary>"123456789" → "•••• 6789". Shows nothing of values shorter than 8.</summary>
    public static string LastFour(string value) => value.Length >= 8 ? "•••• " + value[^4..] : "••••";
}
