namespace CentralVpnController.Domain;

public sealed class CentralEventLog : BaseEntity
{
    public string Level { get; set; } = "Information";
    public string EventType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public Guid? OutlineServerId { get; set; }
    public Guid? OutlineAccessKeyId { get; set; }
}
