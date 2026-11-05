using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CentralVpnController.Infrastructure.Outline;

namespace CentralVpnController.Tests;

public sealed class OutlineCertificatePinTests
{
    [Fact]
    public void Matching_pin_accepts_certificate_and_mismatch_is_rejected()
    {
        using var certificate = CreateCertificate();
        var fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://outline.test/server");
        request.Options.Set(OutlineCertificatePin.RequestOption, fingerprint.ToLowerInvariant());

        Assert.True(OutlineCertificatePin.Validate(request, certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(OutlineCertificatePin.Validate(request, CreateCertificate(), null, SslPolicyErrors.None));
    }

    [Fact]
    public void Without_pin_only_normal_platform_tls_validation_is_accepted()
    {
        using var certificate = CreateCertificate();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://outline.test/server");

        Assert.True(OutlineCertificatePin.Validate(request, certificate, null, SslPolicyErrors.None));
        Assert.False(OutlineCertificatePin.Validate(request, certificate, null, SslPolicyErrors.RemoteCertificateNameMismatch));
    }

    [Theory]
    [InlineData("not-a-fingerprint")]
    [InlineData("ABCDEF")]
    public void Invalid_fingerprint_is_rejected(string fingerprint) =>
        Assert.False(OutlineCertificatePin.TryNormalize(fingerprint, out _));

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=outline.test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
