namespace CentralVpnController.Domain;

public sealed class AccessKeyArchive : BaseEntity
{
    public Guid OutlineServerId { get; set; }
    public string OutlineAccessKeyId { get; set; } = string.Empty;
    public string KeyName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string JsonPayload { get; set; } = string.Empty;
}
