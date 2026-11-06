namespace CentralVpnController.Infrastructure.Usage;

public sealed class DailyUsageSyncOptions
{
    public const string SectionName = "Usage";

    public string RunAt { get; set; } = "01:00";

    public string TimeZoneId { get; set; } = "Asia/Yangon";
}
