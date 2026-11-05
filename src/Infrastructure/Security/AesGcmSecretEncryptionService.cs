using System.Security.Cryptography;
using CentralVpnController.Application.Security;

namespace CentralVpnController.Infrastructure.Security;

public sealed class AesGcmSecretEncryptionService : ISecretEncryptionService
{
    private const string Format = "aesgcm-v1";
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public AesGcmSecretEncryptionService(string? configuredKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            throw new InvalidOperationException("Security:SecretEncryptionKey must be configured.");
        }

        try
        {
            _key = Convert.FromBase64String(configuredKey);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("Security:SecretEncryptionKey must be a base64-encoded AES-256 key.", exception);
        }

        if (_key.Length != KeySize)
        {
            throw new InvalidOperationException("Security:SecretEncryptionKey must decode to exactly 32 bytes.");
        }
    }

    public string Encrypt(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintext = System.Text.Encoding.UTF8.GetBytes(secret);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        return string.Join(
            '.',
            Format,
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(tag),
            Convert.ToBase64String(ciphertext));
    }

    public string Decrypt(string ciphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ciphertext);

        var parts = ciphertext.Split('.');
        if (parts.Length != 4 || parts[0] != Format)
        {
            throw new CryptographicException("Encrypted secret has an invalid format.");
        }

        try
        {
            var nonce = Convert.FromBase64String(parts[1]);
            var tag = Convert.FromBase64String(parts[2]);
            var encrypted = Convert.FromBase64String(parts[3]);
            var plaintext = new byte[encrypted.Length];

            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(nonce, encrypted, tag, plaintext);
            return System.Text.Encoding.UTF8.GetString(plaintext);
        }
        catch (FormatException exception)
        {
            throw new CryptographicException("Encrypted secret has an invalid format.", exception);
        }
        catch (CryptographicException)
        {
            throw new CryptographicException("Encrypted secret could not be authenticated.");
        }
    }
}
