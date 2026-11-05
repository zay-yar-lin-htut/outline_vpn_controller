using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;

namespace CentralVpnController.Infrastructure.Outline;

public static class OutlineCertificatePin
{
    public static readonly HttpRequestOptionsKey<string> RequestOption = new("OutlineCertificateSha256");

    public static bool TryNormalize(string fingerprint, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(fingerprint)) return false;
        var compact = fingerprint.Trim().Replace(":", string.Empty, StringComparison.Ordinal);
        if (compact.Length != 64 || compact.Any(character => !Uri.IsHexDigit(character))) return false;
        normalized = compact.ToUpperInvariant();
        return true;
    }

    public static string Normalize(string fingerprint) =>
        TryNormalize(fingerprint, out var normalized)
            ? normalized
            : throw new ArgumentException("A SHA-256 certificate fingerprint is required.", nameof(fingerprint));

    public static bool Validate(HttpRequestMessage request, X509Certificate2? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (request.Options.TryGetValue(RequestOption, out var expectedPin))
        {
            return certificate is not null && Matches(expectedPin, certificate);
        }

        return errors == SslPolicyErrors.None;
    }

    public static bool Matches(string expectedFingerprint, X509Certificate2 certificate)
    {
        if (!TryNormalize(expectedFingerprint, out var normalized)) return false;
        var expected = Convert.FromHexString(normalized);
        var actual = SHA256.HashData(certificate.RawData);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
