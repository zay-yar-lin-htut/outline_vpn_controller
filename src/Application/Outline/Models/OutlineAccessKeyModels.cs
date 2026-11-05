using System.Text.Json.Serialization;

namespace CentralVpnController.Application.Outline.Models;

public sealed record OutlineAccessKeyCreateRequest(
    [property: JsonPropertyName("name")] string? Name);

public sealed record OutlineAccessKeyDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("port")] int? Port,
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("accessUrl")] string? AccessUrl);

public sealed record OutlineAccessKeyListDto(
    [property: JsonPropertyName("accessKeys")] IReadOnlyList<OutlineAccessKeyDto> AccessKeys);
