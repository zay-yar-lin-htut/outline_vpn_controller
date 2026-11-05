using System.Net;
using System.Net.Http.Json;
using CentralVpnController.Domain;

namespace CentralVpnController.Tests;

public sealed class AccessKeyExpirationTests : IClassFixture<OutlineServerWebApplicationFactory>
{
    private readonly OutlineServerWebApplicationFactory _factory;

    public AccessKeyExpirationTests(OutlineServerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_and_update_expiration_normalize_utc_and_validate_input()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "expiration-create");
        var future = new DateTimeOffset(2030, 12, 1, 6, 30, 0, TimeSpan.FromHours(6.5));

        var create = await client.PostAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys", new
        {
            name = "Expiring Key",
            expiresAt = future
        });
        var created = await create.Content.ReadFromJsonAsync<AccessKeyResponse>();

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.NotNull(created);
        Assert.Equal(future.UtcDateTime, created!.ExpiresAt);
        Assert.Equal(future.UtcDateTime, (await _factory.GetAccessKeyAsync(created.Id))!.ExpiresAt);

        var update = await client.PutAsJsonAsync(
            $"/api/outline-servers/{server.Id}/access-keys/{created.Id}/expiration",
            new { expiresAt = (DateTimeOffset?)null });
        var updated = await update.Content.ReadFromJsonAsync<AccessKeyResponse>();
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Null(updated!.ExpiresAt);

        var past = await client.PutAsJsonAsync(
            $"/api/outline-servers/{server.Id}/access-keys/{created.Id}/expiration",
            new { expiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);

        var invalid = await client.PostAsJsonAsync(
            $"/api/outline-servers/{server.Id}/access-keys",
            new { name = "Invalid", expiresAt = "not-a-timestamp" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Expired_key_is_not_usable_or_assignable_before_worker_runs()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "expiration-api");
        var key = await CreateAccessKeyAsync(client, server.Id);
        await _factory.SetAccessKeyExpirationAsync(key.Id, DateTime.UtcNow.AddMinutes(-1));
        var user = await CreateUserAsync(client);

        var detail = await client.GetAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}");
        var detailBody = await detail.Content.ReadFromJsonAsync<AccessKeyResponse>();
        var assignment = await client.PostAsync($"/api/users/{user.Id}/access-keys/{key.Id}", null);
        var userKeys = await client.GetFromJsonAsync<List<AccessKeyResponse>>($"/api/users/{user.Id}/access-keys");

        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.False(detailBody!.IsActive);
        Assert.Null(detailBody.AccessUrl);
        Assert.Equal(HttpStatusCode.Conflict, assignment.StatusCode);
        Assert.Empty(userKeys!);
    }

    [Fact]
    public async Task Expiration_worker_revokes_expired_key_and_treats_remote_404_as_success()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "expiration-worker");
        var first = await CreateAccessKeyAsync(client, server.Id);
        var second = await CreateAccessKeyAsync(client, server.Id);
        await _factory.SetAccessKeyExpirationAsync(first.Id, DateTime.UtcNow.AddMinutes(-1));
        await _factory.SetAccessKeyExpirationAsync(second.Id, DateTime.UtcNow.AddMinutes(-1));

        StaticOutlineHandler.ReturnNotFoundForDeletes = true;
        int processed;
        try
        {
            processed = await _factory.ExpirationService.ProcessExpiredKeysAsync();
        }
        finally
        {
            StaticOutlineHandler.ReturnNotFoundForDeletes = false;
        }

        Assert.Equal(2, processed);
        Assert.False((await _factory.GetAccessKeyAsync(first.Id))!.IsActive);
        Assert.False((await _factory.GetAccessKeyAsync(second.Id))!.IsActive);
    }

    private async Task<ServerResponse> CreateServerAsync(HttpClient client, string suffix)
    {
        var response = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = $"Phase 8 {suffix} {Guid.NewGuid():N}",
            serverUrl = $"https://{suffix}-{Guid.NewGuid():N}.example.test",
            managementApiKey = "outline-management-secret"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ServerResponse>())!;
    }

    private async Task<AccessKeyResponse> CreateAccessKeyAsync(HttpClient client, Guid serverId)
    {
        var response = await client.PostAsJsonAsync($"/api/outline-servers/{serverId}/access-keys", new
        {
            name = "Phase 8 Key",
            expiresAt = DateTimeOffset.UtcNow.AddDays(2)
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccessKeyResponse>())!;
    }

    private async Task<UserResponse> CreateUserAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/users", new
        {
            externalId = $"phase-8-{Guid.NewGuid():N}",
            displayName = "Expiration User"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserResponse>())!;
    }

    private sealed record ServerResponse(Guid Id);
    private sealed record UserResponse(Guid Id);
    private sealed record AccessKeyResponse(
        Guid Id,
        Guid OutlineServerId,
        string OutlineAccessKeyId,
        string Name,
        string? AccessUrl,
        bool IsActive,
        DateTime? ExpiresAt,
        DateTime CreatedAt,
        DateTime UpdatedAt);
}
