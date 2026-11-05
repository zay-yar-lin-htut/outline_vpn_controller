namespace CentralVpnController.Domain;

public sealed class User : BaseEntity
{
    public string ExternalId { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<UserApiKey> UserApiKeys { get; set; } = new List<UserApiKey>();

    public ICollection<OutlineAccessKey> OutlineAccessKeys { get; set; } = new List<OutlineAccessKey>();
}
