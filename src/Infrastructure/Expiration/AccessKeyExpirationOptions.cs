namespace CentralVpnController.Infrastructure.Expiration;

public sealed class AccessKeyExpirationOptions
{
    public const string SectionName = "Expiration";

    public int PollingIntervalSeconds { get; set; } = 60;

    public TimeSpan PollingInterval => TimeSpan.FromSeconds(Math.Max(1, PollingIntervalSeconds));
}
