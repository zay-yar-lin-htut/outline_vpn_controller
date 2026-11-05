namespace CentralVpnController.Infrastructure.Usage;

public sealed class UsageTrackingOptions
{
    public const string SectionName = "Usage";

    public int PollingIntervalSeconds { get; set; } = 60;

    public TimeSpan PollingInterval => TimeSpan.FromSeconds(Math.Max(1, PollingIntervalSeconds));
}
