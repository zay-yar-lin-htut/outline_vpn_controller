namespace CentralVpnController.Application.Security;

public interface ISecretEncryptionService
{
    string Encrypt(string secret);

    string Decrypt(string ciphertext);
}
