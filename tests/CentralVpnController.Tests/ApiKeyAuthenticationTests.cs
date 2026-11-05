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

public sealed class ApiKeyAuthenticationTests : IClassFixture<ApiKeyWebApplicationFactory>
{
    private readonly ApiKeyWebApplicationFactory _factory;

    public ApiKeyAuthenticationTests(ApiKeyWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_endpoints_are_public()
    {
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/database")).StatusCode);
    }

    [Fact]
    public async Task Missing_and_invalid_keys_are_rejected()
    {
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/api-keys")).StatusCode);

        client.DefaultRequestHeaders.Add("X-API-Key", "mvc_invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/api-keys")).StatusCode);
    }

    [Fact]
    public async Task Valid_key_can_create_and_list_metadata_without_exposing_hash()
    {
        var seeded = await _factory.SeedKeyAsync("seed-create");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", seeded.RawKey);

        var createResponse = await client.PostAsJsonAsync("/api/api-keys", new { name = "Created key" });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<CreateResponse>();
        Assert.NotNull(created);
        Assert.StartsWith("mvc_", created!.ApiKey);

        var listResponse = await client.GetAsync("/api/api-keys");
        var body = await listResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        Assert.DoesNotContain("KeyHash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(seeded.RawKey, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Valid_authentication_updates_last_used_and_revocation_blocks_key()
    {
        var seeded = await _factory.SeedKeyAsync("seed-revoke");
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", seeded.RawKey);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/api-keys")).StatusCode);
        var afterUse = await _factory.GetKeyAsync(seeded.Entity.Id);
        Assert.NotNull(afterUse?.LastUsedAt);
        Assert.Equal(DateTimeKind.Utc, afterUse!.LastUsedAt!.Value.Kind);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/api-keys/{seeded.Entity.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/api-keys")).StatusCode);
    }

    private sealed record CreateResponse(Guid Id, string Name, string ApiKey, string Warning);
}

public sealed class ApiKeyWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = $"ApiKeyTests_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ApplicationDbContext>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(_databaseName));
        });
    }

    public async Task<(ApiKey Entity, string RawKey)> SeedKeyAsync(string name)
    {
        using var scope = Services.CreateScope();
        var secrets = scope.ServiceProvider.GetRequiredService<IApiKeySecretService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rawKey = secrets.GenerateRawKey();
        var entity = new ApiKey { Name = name, KeyHash = secrets.Hash(rawKey) };
        db.ApiKeys.Add(entity);
        await db.SaveChangesAsync();
        return (entity, rawKey);
    }

    public async Task<ApiKey?> GetKeyAsync(Guid id)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.ApiKeys.AsNoTracking().SingleOrDefaultAsync(key => key.Id == id);
    }
}
