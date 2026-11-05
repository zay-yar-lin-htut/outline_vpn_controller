namespace CentralVpnController.Domain;

public sealed class UserApiKey : BaseEntity
{
    public Guid UserId { get; set; }

    public Guid ApiKeyId { get; set; }

    public User User { get; set; } = null!;

    public ApiKey ApiKey { get; set; } = null!;
}
