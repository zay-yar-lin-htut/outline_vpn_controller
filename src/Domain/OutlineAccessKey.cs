namespace CentralVpnController.Domain;

public sealed class OutlineAccessKey : BaseEntity
{
    public Guid OutlineServerId { get; set; }

    public Guid? UserId { get; set; }

    public OutlineServer OutlineServer { get; set; } = null!;

    public User? User { get; set; }

    public string OutlineAccessKeyId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string AccessUrlEncrypted { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTime? ExpiresAt { get; set; }

    public long? DataLimitBytes { get; set; }
}
