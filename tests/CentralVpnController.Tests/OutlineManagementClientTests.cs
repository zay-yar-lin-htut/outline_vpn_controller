using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Outline;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CentralVpnController.Tests;

public sealed class OutlineManagementClientTests
{
    private const string EncryptionKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    [Fact]
    public async Task Active_server_uses_decrypted_bearer_credential_and_typed_server_response()
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                name = "Outline Test",
                serverId = "server-1",
                metricsEnabled = true,
                createdTimestampMs = 123L,
                version = "1.0.0",
                portForNewAccessKeys = 1234,
                hostnameForAccessKeys = "example.test"
            })
        }));
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test/SecretPath", "outline-secret");
        var client = CreateClient(db, encryption, handler);

        var result = await client.GetServerInfoAsync(server.Id);

        Assert.Equal("Outline Test", result.Name);
        Assert.Equal("server-1", result.ServerId);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("https://outline.example.test/SecretPath/server", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("outline-secret", handler.LastRequest.Headers.Authorization.Parameter);
        Assert.False(handler.LastRequest.Headers.Contains("X-API-Key"));
    }

    [Fact]
    public async Task Inactive_server_is_rejected_without_an_http_request()
    {
        var handler = new StubHttpHandler(_ => throw new InvalidOperationException("HTTP must not be called."));
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");
        server.IsActive = false;
        await db.SaveChangesAsync();
        var client = CreateClient(db, encryption, handler);

        await Assert.ThrowsAsync<OutlineServerInactiveException>(() => client.GetServerInfoAsync(server.Id));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Missing_server_and_invalid_credential_fail_before_http()
    {
        var handler = new StubHttpHandler(_ => throw new InvalidOperationException("HTTP must not be called."));
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var client = CreateClient(db, encryption, handler);

        await Assert.ThrowsAsync<OutlineServerNotFoundException>(() => client.GetServerInfoAsync(Guid.NewGuid()));

        var server = new OutlineServer
        {
            Name = "Broken",
            ServerUrl = "https://outline.example.test",
            NormalizedServerUrl = "https://outline.example.test",
            ManagementApiKeyEncrypted = "invalid-ciphertext"
        };
        db.OutlineServers.Add(server);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<OutlineCredentialException>(() => client.GetServerInfoAsync(server.Id));
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, OutlineApiFailureCategory.Authentication)]
    [InlineData(HttpStatusCode.BadRequest, OutlineApiFailureCategory.ClientError)]
    [InlineData(HttpStatusCode.BadGateway, OutlineApiFailureCategory.ServerError)]
    public async Task Non_success_http_responses_are_not_treated_as_success(
        HttpStatusCode statusCode,
        OutlineApiFailureCategory category)
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(statusCode)));
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");
        var client = CreateClient(db, encryption, handler);

        var exception = await Assert.ThrowsAsync<OutlineApiException>(() => client.GetServerInfoAsync(server.Id));

        Assert.Equal(category, exception.Category);
        Assert.Equal((int)statusCode, exception.StatusCode);
    }

    [Fact]
    public async Task Invalid_json_network_failure_and_cancellation_are_safe()
    {
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");

        var invalidJsonHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not-json")
        }));
        var invalidJsonClient = CreateClient(db, encryption, invalidJsonHandler);
        var invalidResponse = await Assert.ThrowsAsync<OutlineApiException>(() => invalidJsonClient.GetServerInfoAsync(server.Id));
        Assert.Equal(OutlineApiFailureCategory.InvalidResponse, invalidResponse.Category);

        var networkHandler = new StubHttpHandler(_ => throw new HttpRequestException("network failure"));
        var networkClient = CreateClient(db, encryption, networkHandler);
        await Assert.ThrowsAsync<OutlineNetworkException>(() => networkClient.GetServerInfoAsync(server.Id));

        var cancellationHandler = new StubHttpHandler(
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)),
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                throw new OperationCanceledException(token);
            });
        var cancellationClient = CreateClient(db, encryption, cancellationHandler);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancellationClient.GetServerInfoAsync(server.Id, cancellation.Token));
    }

    [Fact]
    public async Task Access_key_operations_use_official_paths_and_bearer_authentication()
    {
        var handler = new StubHttpHandler(async request =>
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/access-keys", StringComparison.Ordinal))
            {
                handlerBody = await request.Content!.ReadAsStringAsync();
                return CreateJsonResponse(new
                {
                    id = "remote-1",
                    name = "Remote Key",
                    password = "sensitive-password",
                    port = 1234,
                    method = "chacha20-ietf-poly1305",
                    accessUrl = "ss://sensitive-access-url"
                }, HttpStatusCode.Created);
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath.EndsWith("/access-keys", StringComparison.Ordinal))
            {
                return CreateJsonResponse(new
                {
                    accessKeys = new[]
                    {
                        new { id = "remote-1", name = "Remote Key", password = "hidden", port = 1234, method = "method", accessUrl = "ss://url" }
                    }
                });
            }

            if (request.Method == HttpMethod.Get)
            {
                return CreateJsonResponse(new { id = "remote-1", name = "Remote Key", accessUrl = "ss://url" });
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test/SecretPath", "outline-secret");
        var client = CreateClient(db, encryption, handler);

        var created = await client.CreateAccessKeyAsync(server.Id, new OutlineAccessKeyCreateRequest("My Key"));
        var list = await client.GetAccessKeysAsync(server.Id);
        var single = await client.GetAccessKeyAsync(server.Id, "remote-1");
        await client.DeleteAccessKeyAsync(server.Id, "remote-1");

        Assert.Equal("remote-1", created.Id);
        Assert.Single(list);
        Assert.Equal("remote-1", single.Id);
        Assert.Contains("\"name\":\"My Key\"", handlerBody, StringComparison.Ordinal);
        Assert.Equal("Bearer outline-secret", handler.LastAuthorization);
        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.EndsWith("/access-keys/remote-1", handler.LastRequest!.RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remote_delete_not_found_is_reported_as_an_api_error()
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");
        var client = CreateClient(db, encryption, handler);

        var exception = await Assert.ThrowsAsync<OutlineApiException>(() => client.DeleteAccessKeyAsync(server.Id, "remote-1"));

        Assert.Equal(404, exception.StatusCode);
        Assert.Equal(OutlineApiFailureCategory.ClientError, exception.Category);
    }

    private static string? handlerBody;

    private static HttpResponseMessage CreateJsonResponse(object value, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = JsonContent.Create(value) };

    private static ApplicationDbContext CreateDb() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static OutlineServer AddServer(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        string url,
        string credential)
    {
        var server = new OutlineServer
        {
            Name = "Test Server",
            ServerUrl = url.TrimEnd('/'),
            NormalizedServerUrl = url.TrimEnd('/').ToLowerInvariant(),
            ManagementApiKeyEncrypted = encryption.Encrypt(credential)
        };
        db.OutlineServers.Add(server);
        db.SaveChanges();
        return server;
    }

    private static OutlineManagementClient CreateClient(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        StubHttpHandler handler) => new(
        new StubHttpClientFactory(handler),
        db,
        encryption,
        NullLogger<OutlineManagementClient>.Instance);

    private sealed class StubHttpClientFactory(StubHttpHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> callback,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? cancellableCallback = null)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public HttpRequestMessage? LastRequest { get; private set; }

        public HttpMethod? LastMethod => LastRequest?.Method;

        public string? LastAuthorization => LastRequest?.Headers.Authorization?.ToString();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            return cancellableCallback is null
                ? callback(request)
                : cancellableCallback(request, cancellationToken);
        }

    }
}
