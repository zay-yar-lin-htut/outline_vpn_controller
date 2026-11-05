namespace CentralVpnController.Domain;

public sealed class OutlineAccessKey : BaseEntity
{
    public Guid OutlineServerId { get; set; }

    public OutlineServer OutlineServer { get; set; } = null!;

    public string OutlineAccessKeyId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string AccessUrlEncrypted { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
