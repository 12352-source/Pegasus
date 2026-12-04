using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sls.Domain;

namespace Sls.Infrastructure;

/// <summary>
/// One-time move to the shared key ring: copies the keys this database's encrypted values were made with from
/// the developer's Windows profile into DataProtectionKeys, re-encrypted to the key ring certificate. Only keys
/// the data actually uses are copied (other apps on the same PC share the profile folder). Safe to run again.
/// </summary>
public static class KeyRingMover
{
    public static string DefaultKeyFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASP.NET", "DataProtection-Keys");

    /// <summary><paramref name="Readable"/> of <paramref name="ValuesFound"/> encrypted values can be read through the shared key ring.</summary>
    public sealed record Result(int ValuesFound, int Readable, IReadOnlyList<Guid> Moved, IReadOnlyList<Guid> AlreadyShared, IReadOnlyList<Guid> NotFound);

    public static async Task<Result> MoveAsync(SlsDbContext db, string keyFolder, string connectionString, X509Certificate2 certificate, CancellationToken ct = default)
    {
        var values = await EncryptedValuesAsync(db, ct);
        var used = values.Select(KeyIdOf).OfType<Guid>().ToHashSet();

        var repository = new SqlKeyRepository(connectionString);
        var shared = repository.GetAllElements().Select(IdOf).ToHashSet();
        var local = Directory.Exists(keyFolder)
            ? Directory.GetFiles(keyFolder, "key-*.xml").Select(XElement.Load).ToDictionary(IdOf)
            : [];

        List<Guid> moved = [], alreadyShared = [], notFound = [];
        foreach (var id in used.Order())
        {
            if (shared.Contains(id)) alreadyShared.Add(id);
            else if (local.TryGetValue(id, out var key))
            {
                repository.StoreElement(ReEncrypt(key, certificate), "key-" + id);
                moved.Add(id);
            }
            else notFound.Add(id);
        }

        var protector = SharedProtector(connectionString, certificate);
        var readable = values.Count(v => { try { protector.Unprotect(v); return true; } catch { return false; } });
        return new Result(values.Count, readable, moved, alreadyShared, notFound);
    }

    /// <summary>The key a Data Protection payload was made with: after the 4-byte magic header, its 16-byte id.</summary>
    public static Guid? KeyIdOf(byte[] payload) =>
        payload.Length >= 20 && payload[0] == 0x09 && payload[1] == 0xF0 && payload[2] == 0xC9 && payload[3] == 0xF0
            ? new Guid(payload.AsSpan(4, 16))
            : null;

    /// <summary>Every [Sensitive] column's values, found from the model so a new sensitive column is included.</summary>
    private static async Task<List<byte[]>> EncryptedValuesAsync(SlsDbContext db, CancellationToken ct)
    {
        var values = new List<byte[]>();
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);
            if (table is null) continue;
            foreach (var property in entity.GetProperties().Where(p => p.PropertyInfo?.GetCustomAttribute<SensitiveAttribute>() is not null))
            {
                var column = property.GetColumnName(table.Value);
                var schema = table.Value.Schema is { } s ? $"[{s}]." : "";
#pragma warning disable EF1002 // names come from the model, not user input
                values.AddRange(await db.Database
                    .SqlQueryRaw<byte[]>($"SELECT [{column}] AS [Value] FROM {schema}[{table.Value.Name}] WHERE [{column}] IS NOT NULL")
                    .ToListAsync(ct));
#pragma warning restore EF1002
            }
        }
        return values;
    }

    private static Guid IdOf(XElement key) => Guid.Parse((string)key.Attribute("id")!);

    private static readonly XName EncryptedSecret = XName.Get("encryptedSecret", "http://schemas.asp.net/2015/03/dataProtection");

    /// <summary>A copy of <paramref name="key"/> with its Windows-profile (DPAPI) encrypted secret encrypted to the certificate instead.</summary>
    private static XElement ReEncrypt(XElement key, X509Certificate2 certificate)
    {
        var copy = new XElement(key);
        var secret = copy.Descendants(EncryptedSecret).Single();
        var decryptor = (string?)secret.Attribute("decryptorType") ?? "";
        if (!decryptor.StartsWith(typeof(DpapiXmlDecryptor).FullName + ",", StringComparison.Ordinal))
            throw new InvalidOperationException($"Key {IdOf(key)} isn't protected by the Windows profile ({decryptor}); it can't be moved by this tool.");

        var plain = new DpapiXmlDecryptor().Decrypt(secret.Elements().Single());
        var encrypted = new CertificateXmlEncryptor(certificate, NullLoggerFactory.Instance).Encrypt(plain);
        secret.ReplaceAll(new XAttribute("decryptorType", encrypted.DecryptorType.AssemblyQualifiedName!), encrypted.EncryptedElement);
        return copy;
    }

    /// <summary>The site's own protector, reading keys only from the shared key ring.</summary>
    public static ISensitiveDataProtector SharedProtector(string connectionString, X509Certificate2 certificate)
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName(DependencyInjection.ApplicationName).UseCryptographicAlgorithms(DependencyInjection.KeyAlgorithms).PersistKeysToSlsDatabase(connectionString, certificate);
        return new DataProtectionSensitiveDataProtector(services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>());
    }
}
