using System.Net;
using System.Net.Http.Json;
using CentralVpnController.Domain;

namespace CentralVpnController.Tests;

public sealed class AccessKeyDataLimitTests : IClassFixture<OutlineServerWebApplicationFactory>
{
    private readonly OutlineServerWebApplicationFactory _factory;

    public AccessKeyDataLimitTests(OutlineServerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_set_remove_and_user_response_expose_data_limit_safely()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "limit-lifecycle");
        const long limit = 1_073_741_824;

        var create = await client.PostAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys", new
        {
            name = "Limited Key",
            dataLimitBytes = limit
        });
        var created = await create.Content.ReadFromJsonAsync<AccessKeyResponse>();

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(limit, created!.DataLimitBytes);
        Assert.Contains("\"limit\":{\"bytes\":1073741824}", StaticOutlineHandler.LastCreateBody, StringComparison.Ordinal);

        var stored = await _factory.GetAccessKeyAsync(created.Id);
        Assert.Equal(limit, stored!.DataLimitBytes);

        var update = await client.PutAsJsonAsync(
            $"/api/outline-servers/{server.Id}/access-keys/{created.Id}/data-limit",
            new { dataLimitBytes = 5_000_000_000L });
        var updated = await update.Content.ReadFromJsonAsync<AccessKeyResponse>();
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(5_000_000_000L, updated!.DataLimitBytes);
        Assert.EndsWith($"/access-keys/remote-access-key/data-limit", StaticOutlineHandler.LastDataLimitPath, StringComparison.Ordinal);
        Assert.Contains("\"bytes\":5000000000", StaticOutlineHandler.LastDataLimitBody, StringComparison.Ordinal);
        Assert.Equal("Bearer outline-management-secret", StaticOutlineHandler.LastAuthorization);

        var user = await CreateUserAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/users/{user.Id}/access-keys/{created.Id}", null)).StatusCode);
        var userKeys = await client.GetStringAsync($"/api/users/{user.Id}/access-keys");
        Assert.Contains("\"dataLimitBytes\":5000000000", userKeys, StringComparison.Ordinal);

        var remove = await client.PutAsJsonAsync(
            $"/api/outline-servers/{server.Id}/access-keys/{created.Id}/data-limit",
            new { dataLimitBytes = (long?)null });
        var removed = await remove.Content.ReadFromJsonAsync<AccessKeyResponse>();
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.Null(removed!.DataLimitBytes);
        Assert.Contains("/data-limit", StaticOutlineHandler.LastDataLimitPath, StringComparison.Ordinal);
        Assert.Null((await _factory.GetAccessKeyAsync(created.Id))!.DataLimitBytes);
    }

    [Fact]
    public async Task Data_limit_validation_rejects_zero_negative_and_invalid_values()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "limit-validation");

        var zero = await client.PostAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys", new { name = "Zero", dataLimitBytes = 0 });
        var negative = await client.PostAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys", new { name = "Negative", dataLimitBytes = -1 });
        var fractional = await client.PostAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys", new { name = "Fractional", dataLimitBytes = 1.5 });

        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, fractional.StatusCode);
    }

    [Fact]
    public async Task Failed_remote_limit_update_does_not_change_local_state_and_inactive_keys_cannot_change()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "limit-failure");
        var key = await CreateAccessKeyAsync(client, server.Id, 1234);

        StaticOutlineHandler.ReturnDataLimitFailure = true;
        HttpResponseMessage failed;
        try
        {
            failed = await client.PutAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}/data-limit", new { dataLimitBytes = 9999L });
        }
        finally
        {
            StaticOutlineHandler.ReturnDataLimitFailure = false;
        }

        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal(1234, (await _factory.GetAccessKeyAsync(key.Id))!.DataLimitBytes);

        await client.DeleteAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}");
        var inactive = await client.PutAsJsonAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}/data-limit", new { dataLimitBytes = 7777L });
        Assert.Equal(HttpStatusCode.Conflict, inactive.StatusCode);
        Assert.Equal(1234, (await _factory.GetAccessKeyAsync(key.Id))!.DataLimitBytes);
    }

    [Fact]
    public async Task Explicit_sync_reads_remote_limit_and_usage_on_demand()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "on-demand-sync");
        var key = await CreateAccessKeyAsync(client, server.Id, 1234);

        var before = StaticOutlineHandler.RequestCount;
        var sync = await client.PostAsync($"/api/outline-servers/{server.Id}/sync", null);
        var response = await sync.Content.ReadFromJsonAsync<SyncResponse>();

        Assert.Equal(HttpStatusCode.OK, sync.StatusCode);
        Assert.NotNull(response);
        Assert.True(StaticOutlineHandler.RequestCount > before);
        var stored = await _factory.GetAccessKeyAsync(key.Id);
        Assert.Equal(1234, stored!.DataLimitBytes);

        var usage = await client.GetFromJsonAsync<UsageResponse>(
            $"/api/outline-servers/{server.Id}/access-keys/{key.Id}/usage");
        Assert.Equal(10, usage!.BytesTransferred);
    }

    private async Task<ServerResponse> CreateServerAsync(HttpClient client, string suffix)
    {
        StaticOutlineHandler.CurrentDataLimitBytes = 1234;
        var response = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = $"Phase 9 {suffix} {Guid.NewGuid():N}",
            serverUrl = $"https://{suffix}-{Guid.NewGuid():N}.example.test",
            managementApiKey = "outline-management-secret"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ServerResponse>())!;
    }

    private async Task<AccessKeyResponse> CreateAccessKeyAsync(HttpClient client, Guid serverId, long limit)
    {
        var response = await client.PostAsJsonAsync($"/api/outline-servers/{serverId}/access-keys", new { name = "Limited", dataLimitBytes = limit });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccessKeyResponse>())!;
    }

    private async Task<UserResponse> CreateUserAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/users", new { externalId = $"phase-9-{Guid.NewGuid():N}", displayName = "Limit User" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserResponse>())!;
    }

    private sealed record ServerResponse(Guid Id);
    private sealed record UserResponse(Guid Id);
    private sealed record AccessKeyResponse(Guid Id, long? DataLimitBytes);
    private sealed record SyncResponse(Guid ServerId, int Changed, DateTime SynchronizedAt);
    private sealed record UsageResponse(Guid AccessKeyId, long BytesTransferred);
}
