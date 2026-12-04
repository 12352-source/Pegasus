using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>The algorithm for stored sensitive values is named in code (docs/03 "Encryption"): AES-256-GCM for new keys, and keys made before still open.</summary>
public class EncryptionAlgorithmTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "keyring-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    private IDataProtector Protector(bool pinned)
    {
        var services = new ServiceCollection();
        var builder = services.AddDataProtection().SetApplicationName(DependencyInjection.ApplicationName).PersistKeysToFileSystem(new DirectoryInfo(_folder));
        if (pinned) builder.UseCryptographicAlgorithms(DependencyInjection.KeyAlgorithms);
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>().CreateProtector("Sls.SensitiveFields.v1");
    }

    [Fact]
    public void A_new_key_uses_AES_256_GCM_and_round_trips()
    {
        var protector = Protector(pinned: true);
        var sealedText = protector.Protect("123-45-6789");
        Assert.Equal("123-45-6789", protector.Unprotect(sealedText));

        var keyFile = Assert.Single(Directory.GetFiles(_folder, "key-*.xml"));
        Assert.Contains("AES_256_GCM", File.ReadAllText(keyFile));
    }

    [Fact]
    public void A_value_sealed_with_the_old_default_key_still_opens_after_the_algorithm_is_pinned()
    {
        var sealedText = Protector(pinned: false).Protect("bank-account-1234");
        Assert.Equal("bank-account-1234", Protector(pinned: true).Unprotect(sealedText)); // same key ring, read with the pinned setting
    }
}
