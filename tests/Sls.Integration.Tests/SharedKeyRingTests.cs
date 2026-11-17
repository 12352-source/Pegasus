using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

[Collection(DatabaseCollection.Name)]
public class SharedKeyRingTests(DatabaseFixture fixture) : IDisposable
{
    private readonly string _profileFolder = Directory.CreateTempSubdirectory("sls-keys-").FullName;

    public void Dispose() => Directory.Delete(_profileFolder, recursive: true);

    /// <summary>
    /// A stand-in for the key ring certificate (the real one is made by deploy/new-keyring-certificate.ps1). One for
    /// every test, as on the real database: a key encrypted to some other certificate couldn't be read.
    /// </summary>
    private static readonly X509Certificate2 Certificate = NewCertificate();

    [Fact]
    public void The_certificate_can_come_from_a_pfx_setting_or_file_for_containers()
    {
        using var rsa = RSA.Create(2048);
        using var made = new CertificateRequest("CN=SLS pfx test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var pfx = made.Export(X509ContentType.Pfx, "secret");
        var fromText = SharedKeyRing.LoadCertificate(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [SharedKeyRing.PfxBase64Setting] = Convert.ToBase64String(pfx), [SharedKeyRing.PfxPasswordSetting] = "secret",
        }).Build(), required: true);
        Assert.Equal(made.Thumbprint, fromText!.Thumbprint);
        Assert.True(fromText.HasPrivateKey);

        var file = Path.Combine(_profileFolder, "keyring.pfx");
        File.WriteAllBytes(file, pfx);
        var fromFile = SharedKeyRing.LoadCertificate(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [SharedKeyRing.PfxFileSetting] = file, [SharedKeyRing.PfxPasswordSetting] = "secret",
        }).Build(), required: true);
        Assert.Equal(made.Thumbprint, fromFile!.Thumbprint);
    }

    private static X509Certificate2 NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=SLS key ring test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }

    /// <summary>The site's protector with its keys in a Windows-profile folder, as on a developer's PC before the move.</summary>
    private ISensitiveDataProtector ProfileProtector()
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName(DependencyInjection.ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(_profileFolder)).ProtectKeysWithDpapi();
        return new DataProtectionSensitiveDataProtector(services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>());
    }

    [Fact]
    public async Task Moving_keys_keeps_existing_values_readable_through_the_database()
    {
        var encrypted = ProfileProtector().Protect("987654321");
        var keyId = KeyRingMover.KeyIdOf(encrypted)!.Value;
        await fixture.AsUser(AppUser.SystemUserId, async db =>
        {
            db.Lenders.Add(new Lender { LenderCode = Guid.NewGuid().ToString("N")[..10], LenderName = "Key ring test", AchAccountNumber = encrypted });
            await db.SaveChangesAsync();
        });

        var first = await fixture.AsUser(AppUser.SystemUserId, (_, db) => KeyRingMover.MoveAsync(db, _profileFolder, fixture.ConnectionString, Certificate));
        var again = await fixture.AsUser(AppUser.SystemUserId, (_, db) => KeyRingMover.MoveAsync(db, _profileFolder, fixture.ConnectionString, Certificate));

        Assert.Contains(keyId, first.Moved);
        Assert.Contains(keyId, again.AlreadyShared);
        Assert.DoesNotContain(keyId, again.Moved);
        Assert.Equal("987654321", KeyRingMover.SharedProtector(fixture.ConnectionString, Certificate).Unprotect(encrypted));

        // The stored key is useless without the certificate: its secret is no longer the Windows-profile kind.
        var stored = new SqlKeyRepository(fixture.ConnectionString).GetAllElements().Single(k => (string?)k.Attribute("id") == keyId.ToString());
        Assert.DoesNotContain("DpapiXmlDecryptor", stored.ToString());
        Assert.Contains("EncryptedXmlDecryptor", stored.ToString());
        Assert.Contains(Convert.ToBase64String(Certificate.RawData), stored.ToString()); // encrypted to this certificate
    }

    [Fact]
    public void New_values_are_shared_between_copies_with_the_certificate()
    {
        var pc = KeyRingMover.SharedProtector(fixture.ConnectionString, Certificate);
        var server = KeyRingMover.SharedProtector(fixture.ConnectionString, Certificate);

        Assert.Equal("123-45-6789", server.Unprotect(pc.Protect("123-45-6789")));
    }

    [Fact]
    public void Only_data_protection_payloads_have_a_key_id()
    {
        Assert.Null(KeyRingMover.KeyIdOf([1, 2, 3]));
        Assert.Null(KeyRingMover.KeyIdOf(new byte[40]));
    }
}
