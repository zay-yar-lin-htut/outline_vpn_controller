using System.Net;
using System.Net.Http.Json;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CentralVpnController.Tests;

public sealed class OutlineServerTests : IClassFixture<OutlineServerWebApplicationFactory>
{
    private readonly OutlineServerWebApplicationFactory _factory;

    public OutlineServerTests(OutlineServerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Registration_encrypts_credential_and_returns_safe_metadata()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        const string credential = "outline-test-credential";

        var response = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Singapore 01",
            serverUrl = "https://example-outline.test",
            managementApiKey = credential
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(credential, body, StringComparison.Ordinal);
        Assert.DoesNotContain("ManagementApiKeyEncrypted", body, StringComparison.OrdinalIgnoreCase);

        var server = await _factory.FindServerAsync("Singapore 01");
        Assert.NotNull(server);
        Assert.NotEqual(credential, server!.ManagementApiKeyEncrypted);
        Assert.Equal(credential, _factory.Encryption.Decrypt(server.ManagementApiKeyEncrypted));
    }

    [Fact]
    public async Task Registration_validates_https_name_and_credential()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);

        var insecure = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Invalid",
            serverUrl = "http://example.test",
            managementApiKey = "secret"
        });
        var missingName = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = " ",
            serverUrl = "https://example.test/2",
            managementApiKey = "secret"
        });
        var missingCredential = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Invalid",
            serverUrl = "https://example.test/3",
            managementApiKey = " "
        });

        Assert.Equal(HttpStatusCode.BadRequest, insecure.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingCredential.StatusCode);
    }

    [Fact]
    public async Task Duplicate_url_is_rejected_and_management_endpoints_are_protected()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        var request = new
        {
            name = "Duplicate Test",
            serverUrl = "https://duplicate.example.test/",
            managementApiKey = "secret"
        };

        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync("/api/outline-servers", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/outline-servers", new
            {
                name = "Duplicate Test 2",
                serverUrl = request.serverUrl,
                managementApiKey = request.managementApiKey
            })).StatusCode);

        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/outline-servers")).StatusCode);
    }

    [Fact]
    public async Task Listing_details_credential_update_and_activation_are_safe()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        var create = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Lifecycle Test",
            serverUrl = "https://lifecycle.example.test",
            managementApiKey = "first-secret"
        });
        var created = await create.Content.ReadFromJsonAsync<ServerResponse>();
        Assert.NotNull(created);

        var list = await client.GetStringAsync("/api/outline-servers");
        var detail = await client.GetStringAsync($"/api/outline-servers/{created!.Id}");
        Assert.DoesNotContain("ManagementApiKeyEncrypted", list, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("first-secret", list, StringComparison.Ordinal);
        Assert.DoesNotContain("ManagementApiKeyEncrypted", detail, StringComparison.OrdinalIgnoreCase);

        var before = await _factory.GetServerAsync(created.Id);
        var update = await client.PutAsJsonAsync($"/api/outline-servers/{created.Id}/credential", new
        {
            managementApiKey = "second-secret"
        });
        var after = await _factory.GetServerAsync(created.Id);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.NotEqual(before!.ManagementApiKeyEncrypted, after!.ManagementApiKeyEncrypted);
        Assert.Equal("second-secret", _factory.Encryption.Decrypt(after.ManagementApiKeyEncrypted));

        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync($"/api/outline-servers/{created.Id}/deactivate", null)).StatusCode);
        Assert.False((await _factory.GetServerAsync(created.Id))!.IsActive);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync($"/api/outline-servers/{created.Id}/activate", null)).StatusCode);
        Assert.True((await _factory.GetServerAsync(created.Id))!.IsActive);
    }

    [Fact]
    public async Task Info_endpoint_uses_the_registered_server_and_outline_client()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        var create = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Info Integration",
            serverUrl = "https://integration.example.test",
            managementApiKey = "integration-secret"
        });
        var created = await create.Content.ReadFromJsonAsync<ServerResponse>();
        Assert.NotNull(created);

        var response = await client.GetAsync($"/api/outline-servers/{created!.Id}/info");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("fake-outline-server", body, StringComparison.Ordinal);
        Assert.Equal("Bearer integration-secret", StaticOutlineHandler.LastAuthorization);
    }

    private sealed record ServerResponse(Guid Id, string Name, string ServerUrl, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);
}

public sealed class OutlineServerWebApplicationFactory : WebApplicationFactory<Program>
{
    private const string EncryptionKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private readonly string _databaseName = $"OutlineServerTests_{Guid.NewGuid():N}";

    public ISecretEncryptionService Encryption => Services.GetRequiredService<ISecretEncryptionService>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Security:SecretEncryptionKey", EncryptionKey);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ApplicationDbContext>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(_databaseName));
            services.AddHttpClient("OutlineManagementApi")
                .ConfigurePrimaryHttpMessageHandler(() => new StaticOutlineHandler());
        });
    }

    public HttpClient CreateClientWithKey(string rawKey)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", rawKey);
        return client;
    }

    public async Task<string> SeedApiKeyAsync()
    {
        using var scope = Services.CreateScope();
        var secrets = scope.ServiceProvider.GetRequiredService<IApiKeySecretService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rawKey = secrets.GenerateRawKey();
        db.ApiKeys.Add(new ApiKey { Name = Guid.NewGuid().ToString(), KeyHash = secrets.Hash(rawKey) });
        await db.SaveChangesAsync();
        return rawKey;
    }

    public async Task<OutlineServer?> FindServerAsync(string name)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OutlineServers.AsNoTracking().SingleOrDefaultAsync(server => server.Name == name);
    }

    public async Task<OutlineServer?> GetServerAsync(Guid id)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OutlineServers.AsNoTracking().SingleOrDefaultAsync(server => server.Id == id);
    }
}

public sealed class StaticOutlineHandler : HttpMessageHandler
{
    public static string? LastAuthorization { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        LastAuthorization = request.Headers.Authorization?.ToString();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                name = "fake-outline-server",
                serverId = "fake-server-id",
                metricsEnabled = true,
                createdTimestampMs = 123L,
                version = "test"
            })
        });
    }
}
