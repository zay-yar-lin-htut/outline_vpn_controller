namespace CentralVpnController.Domain;

public sealed class OutlineAccessKeyUsage : BaseEntity
{
    public Guid OutlineAccessKeyId { get; set; }

    public OutlineAccessKey OutlineAccessKey { get; set; } = null!;

    public long BytesTransferred { get; set; }

    public DateTime RecordedAt { get; set; }
}
