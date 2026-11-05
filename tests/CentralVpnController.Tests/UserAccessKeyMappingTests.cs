using System.Net;
using System.Net.Http.Json;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Tests;

public sealed class UserAccessKeyMappingTests : IClassFixture<OutlineServerWebApplicationFactory>
{
    private readonly OutlineServerWebApplicationFactory _factory;

    public UserAccessKeyMappingTests(OutlineServerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task User_management_is_protected_and_external_id_is_unique()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/users")).StatusCode);

        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var externalId = $"user-{Guid.NewGuid():N}";
        var create = await client.PostAsJsonAsync("/api/users", new
        {
            externalId,
            displayName = "  Customer One  "
        });
        var user = await create.Content.ReadFromJsonAsync<UserResponse>();

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.NotNull(user);
        Assert.Equal(externalId, user!.ExternalId);
        Assert.Equal("Customer One", user.DisplayName);
        Assert.True(user.IsActive);

        var duplicate = await client.PostAsJsonAsync("/api/users", new
        {
            externalId,
            displayName = "Duplicate"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/users/{user.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/users/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Assignment_is_idempotent_scoped_and_does_not_call_outline()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "mapping-server");
        var accessKey = await CreateAccessKeyAsync(client, server.Id);
        var firstUser = await CreateUserAsync(client, "first");
        var secondUser = await CreateUserAsync(client, "second");
        var requestsBeforeAssignment = StaticOutlineHandler.RequestCount;

        var assigned = await client.PostAsync($"/api/users/{firstUser.Id}/access-keys/{accessKey.Id}", null);
        var assignedBody = await assigned.Content.ReadFromJsonAsync<AccessKeyResponse>();
        var repeated = await client.PostAsync($"/api/users/{firstUser.Id}/access-keys/{accessKey.Id}", null);
        var conflict = await client.PostAsync($"/api/users/{secondUser.Id}/access-keys/{accessKey.Id}", null);

        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Assert.Equal("ss://sensitive-access-url", assignedBody!.AccessUrl);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(requestsBeforeAssignment, StaticOutlineHandler.RequestCount);
        Assert.Equal(firstUser.Id, (await _factory.GetAccessKeyAsync(accessKey.Id))!.UserId);
    }

    [Fact]
    public async Task User_access_key_list_decrypts_only_owned_keys_and_unassignment_keeps_key()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "list-server");
        var firstKey = await CreateAccessKeyAsync(client, server.Id);
        var secondKey = await CreateAccessKeyAsync(client, server.Id);
        var user = await CreateUserAsync(client, "owner");
        var other = await CreateUserAsync(client, "other");
        await client.PostAsync($"/api/users/{user.Id}/access-keys/{firstKey.Id}", null);
        await client.PostAsync($"/api/users/{other.Id}/access-keys/{secondKey.Id}", null);

        var list = await client.GetFromJsonAsync<List<AccessKeyResponse>>($"/api/users/{user.Id}/access-keys");
        Assert.NotNull(list);
        var owned = Assert.Single(list!);
        Assert.Equal(firstKey.Id, owned.Id);
        Assert.Equal("ss://sensitive-access-url", owned.AccessUrl);
        Assert.DoesNotContain("AccessUrlEncrypted", await client.GetStringAsync($"/api/users/{user.Id}/access-keys"), StringComparison.OrdinalIgnoreCase);

        var beforeUnassignRequests = StaticOutlineHandler.RequestCount;
        var unassigned = await client.DeleteAsync($"/api/users/{user.Id}/access-keys/{firstKey.Id}");
        Assert.Equal(HttpStatusCode.NoContent, unassigned.StatusCode);
        Assert.Equal(beforeUnassignRequests, StaticOutlineHandler.RequestCount);

        var stored = await _factory.GetAccessKeyAsync(firstKey.Id);
        Assert.NotNull(stored);
        Assert.Null(stored!.UserId);
        Assert.True(stored.IsActive);
        Assert.Equal("ss://sensitive-access-url", _factory.Encryption.Decrypt(stored.AccessUrlEncrypted));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/users/{other.Id}/access-keys/{firstKey.Id}", null)).StatusCode);
    }

    [Fact]
    public async Task Inactive_user_or_access_key_cannot_be_assigned()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "inactive-server");
        var key = await CreateAccessKeyAsync(client, server.Id);
        var inactiveUser = await CreateUserAsync(client, "inactive");
        await _factory.SetUserActiveAsync(inactiveUser.Id, false);

        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsync($"/api/users/{inactiveUser.Id}/access-keys/{key.Id}", null)).StatusCode);

        var activeUser = await CreateUserAsync(client, "inactive-key-owner");
        await client.DeleteAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}");
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsync($"/api/users/{activeUser.Id}/access-keys/{key.Id}", null)).StatusCode);
    }

    [Fact]
    public async Task Revoking_a_mapped_key_clears_ownership_but_unrelated_remote_failures_are_not_simulated()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        var server = await CreateServerAsync(client, "revoke-mapping-server");
        var key = await CreateAccessKeyAsync(client, server.Id);
        var user = await CreateUserAsync(client, "revoke-owner");
        await client.PostAsync($"/api/users/{user.Id}/access-keys/{key.Id}", null);

        var revoke = await client.DeleteAsync($"/api/outline-servers/{server.Id}/access-keys/{key.Id}");

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        var stored = await _factory.GetAccessKeyAsync(key.Id);
        Assert.NotNull(stored);
        Assert.False(stored!.IsActive);
        Assert.Null(stored.UserId);
    }

    private async Task<ServerResponse> CreateServerAsync(HttpClient client, string suffix)
    {
        var response = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = $"Phase 7 {suffix} {Guid.NewGuid():N}",
            serverUrl = $"https://{suffix}-{Guid.NewGuid():N}.example.test",
            managementApiKey = "outline-management-secret"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ServerResponse>())!;
    }

    private async Task<AccessKeyResponse> CreateAccessKeyAsync(HttpClient client, Guid serverId)
    {
        var response = await client.PostAsJsonAsync($"/api/outline-servers/{serverId}/access-keys", new { name = "Phase 7 Key" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccessKeyResponse>())!;
    }

    private async Task<UserResponse> CreateUserAsync(HttpClient client, string suffix)
    {
        var response = await client.PostAsJsonAsync("/api/users", new
        {
            externalId = $"phase-7-{suffix}-{Guid.NewGuid():N}",
            displayName = suffix
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserResponse>())!;
    }

    private sealed record ServerResponse(Guid Id, string Name, string ServerUrl, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);

    private sealed record UserResponse(Guid Id, string ExternalId, string? DisplayName, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);

    private sealed record AccessKeyResponse(Guid Id, Guid OutlineServerId, string OutlineAccessKeyId, string Name, string? AccessUrl, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);
}
