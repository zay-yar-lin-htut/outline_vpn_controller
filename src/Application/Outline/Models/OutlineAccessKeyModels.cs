using System.Text.Json.Serialization;

namespace CentralVpnController.Application.Outline.Models;

public sealed record OutlineAccessKeyCreateRequest(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("limit")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OutlineDataLimitRequest? Limit = null);

public sealed record OutlineDataLimitRequest(
    [property: JsonPropertyName("bytes")] long Bytes);

public sealed record OutlineAccessKeyDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("port")] int? Port,
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("accessUrl")] string? AccessUrl,
    [property: JsonPropertyName("dataLimit")] OutlineDataLimitRequest? DataLimit = null);

public sealed record OutlineAccessKeyListDto(
    [property: JsonPropertyName("accessKeys")] IReadOnlyList<OutlineAccessKeyDto> AccessKeys);
