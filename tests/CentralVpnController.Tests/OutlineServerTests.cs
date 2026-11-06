using System.Net;
using System.Net.Http.Json;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Expiration;
using CentralVpnController.Infrastructure.Outline;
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
    public async Task Registration_stores_normalized_certificate_pin_without_returning_it()
    {
        var client = _factory.CreateClientWithKey(await _factory.SeedApiKeyAsync());
        const string pin = "cf:5f:ef:72:dc:b8:16:64:56:cb:41:18:ab:e5:de:15:75:fa:20:42:a2:ef:0e:9d:7a:c1:ce:c1:bf:68:d1:59";
        var response = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Pinned server",
            serverUrl = "https://pinned-outline.test/management-path",
            managementApiKey = "sensitive-outline-key",
            certificateSha256 = pin
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("CertificateSha256", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sensitive-outline-key", responseBody, StringComparison.Ordinal);
        var server = await _factory.FindServerAsync("Pinned server");
        Assert.Equal(pin.Replace(":", string.Empty, StringComparison.Ordinal).ToUpperInvariant(), server!.CertificateSha256);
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
    public async Task Client_cors_allows_only_configured_development_origins()
    {
        var client = _factory.CreateClient();
        using var allowed = new HttpRequestMessage(HttpMethod.Options, "/api/outline-servers");
        allowed.Headers.Add("Origin", "http://localhost:5173");
        allowed.Headers.Add("Access-Control-Request-Method", "GET");
        allowed.Headers.Add("Access-Control-Request-Headers", "x-api-key");
        using var allowedResponse = await client.SendAsync(allowed);

        using var denied = new HttpRequestMessage(HttpMethod.Options, "/api/outline-servers");
        denied.Headers.Add("Origin", "https://untrusted.example");
        denied.Headers.Add("Access-Control-Request-Method", "GET");
        using var deniedResponse = await client.SendAsync(denied);

        Assert.Equal("http://localhost:5173", allowedResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(deniedResponse.Headers.Contains("Access-Control-Allow-Origin"));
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

    [Fact]
    public async Task Access_key_endpoints_persist_encrypted_url_and_revoke_by_central_id()
    {
        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        var createServer = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Access Key Server",
            serverUrl = "https://access-key.example.test",
            managementApiKey = "outline-management-secret"
        });
        var server = await createServer.Content.ReadFromJsonAsync<ServerResponse>();
        Assert.NotNull(server);

        var create = await client.PostAsJsonAsync($"/api/outline-servers/{server!.Id}/access-keys", new { name = "Client Key" });
        var created = await create.Content.ReadFromJsonAsync<AccessKeyResponse>();

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.NotNull(created);
        Assert.Equal("remote-access-key", created!.OutlineAccessKeyId);
        Assert.Equal("ss://sensitive-access-url", created.AccessUrl);
        Assert.DoesNotContain("sensitive-password", await create.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var stored = await _factory.GetAccessKeyAsync(created.Id);
        Assert.NotNull(stored);
        Assert.NotEqual("ss://sensitive-access-url", stored!.AccessUrlEncrypted);
        Assert.Equal("ss://sensitive-access-url", _factory.Encryption.Decrypt(stored.AccessUrlEncrypted));

        var list = await client.GetAsync($"/api/outline-servers/{server.Id}/access-keys");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("ss://sensitive-access-url", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var delete = await client.DeleteAsync($"/api/outline-servers/{server.Id}/access-keys/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.False((await _factory.GetAccessKeyAsync(created.Id))!.IsActive);

        var revoked = await client.GetAsync($"/api/outline-servers/{server.Id}/access-keys/{created.Id}");
        Assert.DoesNotContain("sensitive-access-url", await revoked.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_key_endpoints_require_central_api_key_and_scope_single_key_to_server()
    {
        var anonymous = _factory.CreateClient();
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/outline-servers/{id}/access-keys")).StatusCode);

        var seeded = await _factory.SeedApiKeyAsync();
        var client = _factory.CreateClientWithKey(seeded);
        var first = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "First Key Scope",
            serverUrl = "https://first-key-scope.example.test",
            managementApiKey = "secret"
        });
        var second = await client.PostAsJsonAsync("/api/outline-servers", new
        {
            name = "Second Key Scope",
            serverUrl = "https://second-key-scope.example.test",
            managementApiKey = "secret"
        });
        var firstServer = await first.Content.ReadFromJsonAsync<ServerResponse>();
        var secondServer = await second.Content.ReadFromJsonAsync<ServerResponse>();
        var created = await client.PostAsJsonAsync($"/api/outline-servers/{firstServer!.Id}/access-keys", new { name = "Scoped" });
        var key = await created.Content.ReadFromJsonAsync<AccessKeyResponse>();

        var wrongServer = await client.GetAsync($"/api/outline-servers/{secondServer!.Id}/access-keys/{key!.Id}");

        Assert.Equal(HttpStatusCode.NotFound, wrongServer.StatusCode);
    }

    private sealed record ServerResponse(Guid Id, string Name, string ServerUrl, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);

    private sealed record AccessKeyResponse(Guid Id, Guid OutlineServerId, string OutlineAccessKeyId, string Name, string? AccessUrl, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);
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

    public async Task<OutlineAccessKey?> GetAccessKeyAsync(Guid id)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OutlineAccessKeys.AsNoTracking().SingleOrDefaultAsync(key => key.Id == id);
    }

    public async Task SetUserActiveAsync(Guid id, bool isActive)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(x => x.Id == id);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    public async Task SetAccessKeyExpirationAsync(Guid id, DateTime? expiresAt)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var key = await db.OutlineAccessKeys.SingleAsync(x => x.Id == id);
        key.ExpiresAt = expiresAt;
        await db.SaveChangesAsync();
    }

    public AccessKeyExpirationService ExpirationService =>
        Services.GetRequiredService<AccessKeyExpirationService>();
}

public sealed class StaticOutlineHandler : HttpMessageHandler
{
    public static string? LastAuthorization { get; private set; }

    public static string? LastDataLimitBody { get; private set; }

    public static string? LastDataLimitPath { get; private set; }

    public static string? LastCreateBody { get; private set; }

    public static bool ReturnDataLimitFailure { get; set; }

    public static long? CurrentDataLimitBytes { get; set; } = 1234;

    public static int RequestCount { get; private set; }

    public static bool ReturnNotFoundForDeletes { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestCount++;
        LastAuthorization = request.Headers.Authorization?.ToString();

        if (request.RequestUri?.AbsolutePath.EndsWith("/data-limit", StringComparison.Ordinal) == true)
        {
            LastDataLimitPath = request.RequestUri.AbsolutePath;
            if (request.Content is not null)
            {
                LastDataLimitBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }
            if (request.Method == HttpMethod.Get)
            {
                if (CurrentDataLimitBytes is null)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { limit = new { bytes = CurrentDataLimitBytes.Value } })
                };
            }
            if (request.Method == HttpMethod.Put && !ReturnDataLimitFailure)
            {
                var body = await request.Content!.ReadFromJsonAsync<Dictionary<string, Dictionary<string, long>>>(cancellationToken);
                CurrentDataLimitBytes = body?.GetValueOrDefault("limit")?.GetValueOrDefault("bytes");
            }
            if (request.Method == HttpMethod.Delete && !ReturnDataLimitFailure)
            {
                CurrentDataLimitBytes = null;
            }
            return new HttpResponseMessage(ReturnDataLimitFailure ? HttpStatusCode.BadGateway : HttpStatusCode.NoContent);
        }

        if (request.RequestUri?.AbsolutePath.EndsWith("/metrics/transfer", StringComparison.Ordinal) == true)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    bytesTransferredByUserId = new Dictionary<string, long>
                    {
                        ["remote-access-key"] = 10L
                    }
                })
            };
        }

        if (request.RequestUri?.AbsolutePath.EndsWith("/access-keys", StringComparison.Ordinal) == true)
        {
            if (request.Method == HttpMethod.Post)
            {
                LastCreateBody = request.Content is null
                    ? null
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new
                    {
                        id = "remote-access-key",
                        name = "Remote Access Key",
                        password = "sensitive-password",
                        port = 1234,
                        method = "chacha20-ietf-poly1305",
                        accessUrl = "ss://sensitive-access-url"
                    })
                };
            }

            if (request.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(
                    ReturnNotFoundForDeletes ? HttpStatusCode.NotFound : HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    accessKeys = new[]
                    {
                        new { id = "remote-access-key", name = "Remote Access Key", accessUrl = "ss://sensitive-access-url", dataLimit = new { bytes = 1234L } }
                    }
                })
            };
        }

        if (request.RequestUri?.AbsolutePath.Contains("/access-keys/", StringComparison.Ordinal) == true)
        {
            if (request.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(
                    ReturnNotFoundForDeletes ? HttpStatusCode.NotFound : HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { id = "remote-access-key", name = "Remote Access Key", accessUrl = "ss://sensitive-access-url" })
            };
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                name = "fake-outline-server",
                serverId = "fake-server-id",
                metricsEnabled = true,
                createdTimestampMs = 123L,
                version = "test"
            })
        };
    }
}
