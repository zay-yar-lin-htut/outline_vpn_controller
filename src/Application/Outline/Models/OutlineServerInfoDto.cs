using System.Text.Json.Serialization;

namespace CentralVpnController.Application.Outline.Models;

public sealed record OutlineServerInfoDto(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("serverId")] string? ServerId,
    [property: JsonPropertyName("metricsEnabled")] bool MetricsEnabled,
    [property: JsonPropertyName("createdTimestampMs")] long CreatedTimestampMs,
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("portForNewAccessKeys")] int? PortForNewAccessKeys,
    [property: JsonPropertyName("hostnameForAccessKeys")] string? HostnameForAccessKeys,
    [property: JsonPropertyName("accessKeyDataLimit")] OutlineDataLimitDto? AccessKeyDataLimit);

public sealed record OutlineDataLimitDto(
    [property: JsonPropertyName("bytes")] long Bytes);
