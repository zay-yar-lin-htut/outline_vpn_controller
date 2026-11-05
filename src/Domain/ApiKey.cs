namespace CentralVpnController.Domain;

public sealed class ApiKey : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTime? LastUsedAt { get; set; }

    public ICollection<UserApiKey> UserApiKeys { get; set; } = new List<UserApiKey>();
}
