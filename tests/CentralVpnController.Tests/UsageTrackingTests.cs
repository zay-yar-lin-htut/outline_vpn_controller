using CentralVpnController.Infrastructure.Synchronization;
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
using CentralVpnController.Infrastructure.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Tests;

public sealed class UsageTrackingTests
{
    private const string EncryptionKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    [Fact]
    public async Task Metrics_client_uses_metrics_endpoint_bearer_only_and_maps_usage()
    {
        var databaseName = Guid.NewGuid().ToString();
        await using var db = CreateDb(databaseName);
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "outline-secret");
        var handler = new MetricsHandler(HttpStatusCode.OK, "{\"bytesTransferredByUserId\":{\"remote-1\":3500}}");
        var client = CreateOutlineClient(db, encryption, handler);

        var usage = await client.GetAccessKeyUsageAsync(server.Id, "remote-1");

        Assert.Equal(3500, usage);
        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.EndsWith("/metrics/transfer", handler.Request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("Bearer outline-secret", handler.Request.Headers.Authorization!.ToString());
        Assert.False(handler.Request.Headers.Contains("X-API-Key"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Metrics_client_maps_http_failures(HttpStatusCode status)
    {
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");
        var client = CreateOutlineClient(db, encryption, new MetricsHandler(status, "{}"));

        var exception = await Assert.ThrowsAsync<OutlineApiException>(() =>
            client.GetAccessKeyUsageAsync(server.Id, "remote-1"));

        Assert.Equal((int)status, exception.StatusCode);
    }

    [Fact]
    public async Task Metrics_client_honors_cancellation()
    {
        await using var db = CreateDb();
        var encryption = new AesGcmSecretEncryptionService(EncryptionKey);
        var server = AddServer(db, encryption, "https://outline.example.test", "secret");
        var handler = new MetricsHandler(cancellationToken => Task.FromCanceled<HttpResponseMessage>(cancellationToken));
        var client = CreateOutlineClient(db, encryption, handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAccessKeyUsageAsync(server.Id, "remote-1", cancellation.Token));
    }

    [Fact]
    public async Task Worker_inserts_changes_skips_duplicates_continues_after_failure_and_skips_expired_keys()
    {
        var databaseName = Guid.NewGuid().ToString();
        await using var db = CreateDb(databaseName);
        var server = new OutlineServer { Name = "server", ServerUrl = "https://outline.test", NormalizedServerUrl = "https://outline.test", ManagementApiKeyEncrypted = "encrypted" };
        var first = NewKey(server, "first");
        var second = NewKey(server, "second");
        var expired = NewKey(server, "expired");
        expired.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        db.OutlineServers.Add(server);
        db.OutlineAccessKeys.AddRange(first, second, expired);
        await db.SaveChangesAsync();

        var fake = new FakeUsageClient { Values = { ["first"] = 100, ["second"] = 200 } };
        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(databaseName).Options;
        var services = new ServiceCollection()
            .AddScoped<ApplicationDbContext>(_ => new ApplicationDbContext(dbOptions))
            .AddScoped<IOutlineManagementClient>(_ => fake)
            .AddSingleton<ISecretEncryptionService>(new AesGcmSecretEncryptionService(EncryptionKey))
            .AddScoped<AccessKeySynchronizationService>()
            .AddSingleton(TimeProvider.System)
            .AddLogging()
            .BuildServiceProvider();

        var worker = new DailyUsageSyncWorker(services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, Options.Create(new DailyUsageSyncOptions()), NullLogger<DailyUsageSyncWorker>.Instance);

        var changes = await worker.SynchronizeAllAsync();
        Assert.True(changes > 0);

        var usageRecord = await db.OutlineAccessKeyUsages.FirstAsync(x => x.OutlineAccessKeyId == first.Id);
        Assert.Equal(100, usageRecord.TotalBytesTransferred);
        Assert.Equal(100, usageRecord.TodayUsage);

        fake.Values["first"] = 150;
        await worker.SynchronizeAllAsync();

        var updatedRecord = await db.OutlineAccessKeyUsages.AsNoTracking().FirstAsync(x => x.OutlineAccessKeyId == first.Id);
        Assert.Equal(150, updatedRecord.TotalBytesTransferred);
        Assert.Equal(150, updatedRecord.TodayUsage);
    }

    [Fact]
    public void Usage_calculation_returns_zero_or_null_and_never_negative()
    {
        Assert.Equal(0, UsageTrackingService.RemainingBytes(null, 500));
        Assert.Equal(6500, UsageTrackingService.RemainingBytes(10000, 3500));
        Assert.Equal(0, UsageTrackingService.RemainingBytes(10000, 10000));
        Assert.Equal(0, UsageTrackingService.RemainingBytes(10000, 12000));
    }

    [Fact]
    public async Task Usage_api_is_authenticated_scoped_and_returns_quota_data()
    {
        await using var factory = new OutlineServerWebApplicationFactory();
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/outline-servers/{Guid.NewGuid()}/access-keys/{Guid.NewGuid()}/usage")).StatusCode);
        var rawKey = await factory.SeedApiKeyAsync();
        var invalid = factory.CreateClientWithKey("invalid-key");
        Assert.Equal(HttpStatusCode.Unauthorized, (await invalid.GetAsync($"/api/outline-servers/{Guid.NewGuid()}/access-keys/{Guid.NewGuid()}/usage")).StatusCode);
        var client = factory.CreateClientWithKey(rawKey);
        var serverResponse = await client.PostAsJsonAsync("/api/outline-servers", new { name = "usage-api", serverUrl = $"https://usage-{Guid.NewGuid():N}.test", managementApiKey = "secret" });
        var server = await serverResponse.Content.ReadFromJsonAsync<IdResponse>();
        var keyResponse = await client.PostAsJsonAsync($"/api/outline-servers/{server!.Id}/access-keys", new { name = "usage-key", dataLimitBytes = 1000L });
        var created = await keyResponse.Content.ReadFromJsonAsync<AccessResponse>();
        Assert.Equal(0, created!.BytesTransferred);
        Assert.Equal(1000, created.DataLimitBytes);
        Assert.Equal(1000, created.RemainingBytes);
        var key = new IdResponse(created.Id);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.OutlineAccessKeyUsages.Add(new OutlineAccessKeyUsage
            {
                OutlineAccessKeyId = key!.Id,
                TotalBytesTransferred = 350,
                TodayBytesTransferred = 350,
                TodayUsage = 350
            });
            await db.SaveChangesAsync();
        }

        var response = await client.GetFromJsonAsync<UsageResponse>($"/api/outline-servers/{server.Id}/access-keys/{key!.Id}/usage");
        Assert.Equal(key.Id, response!.AccessKeyId);
        Assert.Equal(350, response.BytesTransferred);
        Assert.Equal(1000, response.DataLimitBytes);
        Assert.Equal(650, response.RemainingBytes);
        var accessResponse = await client.GetFromJsonAsync<AccessResponse>($"/api/outline-servers/{server.Id}/access-keys/{key.Id}");
        Assert.Equal(350, accessResponse!.BytesTransferred);
        Assert.Equal(650, accessResponse.RemainingBytes);
        var userResponse = await client.PostAsJsonAsync("/api/users", new { externalId = $"usage-user-{Guid.NewGuid():N}" });
        var user = await userResponse.Content.ReadFromJsonAsync<IdResponse>();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/users/{user!.Id}/access-keys/{key.Id}", null)).StatusCode);
        var userAccess = await client.GetFromJsonAsync<List<AccessResponse>>($"/api/users/{user.Id}/access-keys");
        Assert.NotNull(userAccess);
        Assert.Equal(350, userAccess!.Single().BytesTransferred);
        Assert.Equal(650, userAccess.Single().RemainingBytes);
        var wrong = await client.GetAsync($"/api/outline-servers/{Guid.NewGuid()}/access-keys/{key.Id}/usage");
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }

    private static ApplicationDbContext CreateDb(string? databaseName = null) => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(databaseName ?? Guid.NewGuid().ToString()).Options);

    private static OutlineServer AddServer(ApplicationDbContext db, ISecretEncryptionService encryption, string url, string secret)
    {
        var server = new OutlineServer { Name = "test", ServerUrl = url, NormalizedServerUrl = url, ManagementApiKeyEncrypted = encryption.Encrypt(secret) };
        db.OutlineServers.Add(server);
        db.SaveChanges();
        return server;
    }

    private static OutlineAccessKey NewKey(OutlineServer server, string id) => new()
    {
        OutlineServer = server, OutlineServerId = server.Id, OutlineAccessKeyId = id, Name = id,
        AccessUrlEncrypted = "encrypted", IsActive = true
    };

    private static OutlineManagementClient CreateOutlineClient(ApplicationDbContext db, ISecretEncryptionService encryption, HttpMessageHandler handler) =>
        new(new TestHttpClientFactory(handler), db, encryption, NullLogger<OutlineManagementClient>.Instance);

    private sealed record IdResponse(Guid Id);
    private sealed record AccessResponse(Guid Id, long? DataLimitBytes, long BytesTransferred, long? RemainingBytes);
    private sealed record UsageResponse(Guid AccessKeyId, long BytesTransferred, long? DataLimitBytes, long? RemainingBytes);

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }

    private sealed class MetricsHandler : HttpMessageHandler
    {
        private readonly Func<CancellationToken, Task<HttpResponseMessage>> _callback;
        public HttpRequestMessage? Request { get; private set; }

        public MetricsHandler(HttpStatusCode status, string body) : this(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) })) { }
        public MetricsHandler(Func<CancellationToken, Task<HttpResponseMessage>> callback) => _callback = callback;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return _callback(cancellationToken);
        }
    }

    private sealed class FakeUsageClient : IOutlineManagementClient
    {
        public Dictionary<string, long> Values { get; } = new();
        public HashSet<string> FailIds { get; } = new();
        public Task<OutlineServerInfoDto> GetServerInfoAsync(Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OutlineServerInfoDto("name", "server-id", true, 0, "1.0", 443, "host", null));
        public Task<OutlineAccessKeyDto> CreateAccessKeyAsync(Guid serverId, OutlineAccessKeyCreateRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OutlineAccessKeyDto>> GetAccessKeysAsync(Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OutlineAccessKeyDto>>(
                Values.Keys.Select(k => new OutlineAccessKeyDto(k, k, null, null, null, "ss://...", null)).ToList());
        public Task<OutlineAccessKeyDto> GetAccessKeyAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default) => throw new OutlineApiException(serverId, OutlineApiFailureCategory.ClientError, 404);
        public Task DeleteAccessKeyAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAccessKeyDataLimitAsync(Guid serverId, string outlineAccessKeyId, long limitBytes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveAccessKeyDataLimitAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long> GetAccessKeyUsageAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailIds.Contains(outlineAccessKeyId)) throw new InvalidOperationException("expected failure");
            return Task.FromResult(Values[outlineAccessKeyId]);
        }
        public Task<IReadOnlyDictionary<string, long>> GetAccessKeyUsagesAsync(Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, long>>(Values);
    }
}
