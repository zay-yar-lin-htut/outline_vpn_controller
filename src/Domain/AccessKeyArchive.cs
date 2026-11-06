namespace CentralVpnController.Domain;

public sealed class AccessKeyArchive : BaseEntity
{
    public Guid OutlineServerId { get; set; }
    public string OutlineAccessKeyId { get; set; } = string.Empty;
    public string KeyName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string JsonPayload { get; set; } = string.Empty;
}

public sealed class CentralEventLog : BaseEntity
{
    public string Level { get; set; } = "Information";
    public string EventType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public Guid? OutlineServerId { get; set; }
    public Guid? OutlineAccessKeyId { get; set; }
}
