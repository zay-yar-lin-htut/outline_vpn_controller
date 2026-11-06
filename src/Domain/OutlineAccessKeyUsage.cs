namespace CentralVpnController.Domain;

public sealed class OutlineAccessKeyUsage : BaseEntity
{
    public Guid OutlineAccessKeyId { get; set; }

    public OutlineAccessKey OutlineAccessKey { get; set; } = null!;

    public long TotalBytesTransferred { get; set; }

    public long TodayBytesTransferred { get; set; }

    public long TodayUsage { get; set; }
}
