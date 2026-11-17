using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sls.Infrastructure;

/// <summary>
/// Keeps the Data Protection keys in the DataProtectionKeys table, encrypted with the key ring certificate, so
/// every copy of the site on this database (the developer's PC, the helmsdev02 test copy) reads what the others
/// encrypted. See docs/03-security-and-permissions.md, "Encryption keys". Phase 9 replaces it with Cloud KMS.
/// </summary>
public static class SharedKeyRing
{
    public const string ThumbprintSetting = "DataProtection:CertificateThumbprint";
    public const string PfxFileSetting = "DataProtection:CertificatePfxFile";
    public const string PfxBase64Setting = "DataProtection:CertificatePfxBase64";
    public const string PfxPasswordSetting = "DataProtection:CertificatePfxPassword";

    /// <summary>
    /// The key ring certificate named by <see cref="ThumbprintSetting"/>, from the user's or the machine's
    /// personal store. Null when the setting is empty and not <paramref name="required"/> (keys then stay in the
    /// Windows profile, as before).
    /// </summary>
    public static X509Certificate2? LoadCertificate(IConfiguration configuration, bool required)
    {
        // In a container there is no Windows certificate store: the .pfx comes from a mounted file or, as an AWS secret
        // can only be an environment variable, as base64 text. Its password is a secret too (docs/10-portability-plan.md, B).
        var password = configuration[PfxPasswordSetting];
        if (configuration[PfxFileSetting] is { Length: > 0 } pfxFile)
            return X509CertificateLoader.LoadPkcs12FromFile(pfxFile, password);
        if (configuration[PfxBase64Setting] is { Length: > 0 } pfxBase64)
            return X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(pfxBase64), password);

        var thumbprint = configuration[ThumbprintSetting]?.Replace(" ", "").Trim();
        if (string.IsNullOrEmpty(thumbprint))
            return required
                ? throw new InvalidOperationException($"{ThumbprintSetting} isn't set (nor a .pfx file or base64 setting). Outside development the site needs the key ring certificate (see README, \"Test copy on helmsdev02\").")
                : null;

        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            store.Open(OpenFlags.ReadOnly);
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
            if (found.Count > 0 && found[0].HasPrivateKey) return found[0];
        }
        throw new InvalidOperationException(
            $"The key ring certificate {thumbprint} ({ThumbprintSetting}) isn't in the personal certificate store of this user or machine, "
            + "or this account can't read its private key (see README, \"Test copy on helmsdev02\").");
    }

    /// <summary>Reads and writes the keys in the database, encrypted to <paramref name="certificate"/>.</summary>
    public static IDataProtectionBuilder PersistKeysToSlsDatabase(this IDataProtectionBuilder builder, string connectionString, X509Certificate2 certificate)
    {
        builder.Services.Configure<KeyManagementOptions>(o => o.XmlRepository = new SqlKeyRepository(connectionString));
        return builder.ProtectKeysWithCertificate(certificate).UnprotectKeysWithAnyCertificate(certificate);
    }
}

/// <summary>The DataProtectionKeys table (created by a migration, but not in the EF model). Keys are only ever added.</summary>
public sealed class SqlKeyRepository(string connectionString) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand("SELECT [Xml] FROM [DataProtectionKeys] ORDER BY [Id]", connection);
        using var reader = command.ExecuteReader();
        var keys = new List<XElement>();
        while (reader.Read()) keys.Add(XElement.Parse(reader.GetString(0)));
        return keys;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand("INSERT INTO [DataProtectionKeys] ([FriendlyName], [Xml]) VALUES (@name, @xml)", connection);
        command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 100).Value = (object?)friendlyName ?? DBNull.Value;
        command.Parameters.Add("@xml", System.Data.SqlDbType.NVarChar, -1).Value = element.ToString(SaveOptions.DisableFormatting);
        command.ExecuteNonQuery();
    }
}
