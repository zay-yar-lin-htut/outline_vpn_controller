namespace CentralVpnController.Domain;

public sealed class OutlineServer : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public string ServerUrl { get; set; } = string.Empty;

    public string NormalizedServerUrl { get; set; } = string.Empty;

    public string ManagementApiKeyEncrypted { get; set; } = string.Empty;

    public string? CertificateSha256 { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<OutlineAccessKey> AccessKeys { get; } = new List<OutlineAccessKey>();
}
