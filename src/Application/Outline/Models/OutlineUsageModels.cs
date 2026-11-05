using System.Text.Json.Serialization;

namespace CentralVpnController.Application.Outline.Models;

public sealed record OutlineMetricsDto(
    [property: JsonPropertyName("bytesTransferredByUserId")]
    IReadOnlyDictionary<string, long>? BytesTransferredByUserId);
