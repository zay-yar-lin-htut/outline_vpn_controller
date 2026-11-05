namespace CentralVpnController.Application.Security;

public interface IApiKeySecretService
{
    string GenerateRawKey();

    string Hash(string rawKey);

    bool Verify(string rawKey, string encodedHash);
}
