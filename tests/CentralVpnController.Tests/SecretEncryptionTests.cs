using System.Security.Cryptography;
using CentralVpnController.Infrastructure.Security;

namespace CentralVpnController.Tests;

public sealed class SecretEncryptionTests
{
    private const string Key = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    [Fact]
    public void Encrypt_and_decrypt_round_trip_without_plaintext_storage()
    {
        var service = new AesGcmSecretEncryptionService(Key);
        const string plaintext = "outline-management-secret";

        var encrypted = service.Encrypt(plaintext);

        Assert.NotEqual(plaintext, encrypted);
        Assert.Equal(plaintext, service.Decrypt(encrypted));
    }

    [Fact]
    public void Missing_or_invalid_key_configuration_fails_safely()
    {
        Assert.Throws<InvalidOperationException>(() => new AesGcmSecretEncryptionService(null));
        Assert.Throws<InvalidOperationException>(() => new AesGcmSecretEncryptionService("not-base64"));
        Assert.Throws<InvalidOperationException>(() => new AesGcmSecretEncryptionService("AQ=="));
    }

    [Fact]
    public void Tampered_ciphertext_is_rejected()
    {
        var service = new AesGcmSecretEncryptionService(Key);
        var encrypted = service.Encrypt("secret");
        var tampered = encrypted[..^1] + (encrypted[^1] == 'A' ? 'B' : 'A');

        Assert.Throws<CryptographicException>(() => service.Decrypt(tampered));
    }
}
