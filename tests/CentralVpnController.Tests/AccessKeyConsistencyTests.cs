using CentralVpnController.Api.Models;
using CentralVpnController.Api.Controllers;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace CentralVpnController.Tests;

public sealed class AccessKeyConsistencyTests
{
    [Fact]
    public async Task Create_compensates_remote_key_when_local_persistence_fails()
    {
        var databaseName = $"Compensation_{Guid.NewGuid():N}";
        var encryption = new AesGcmSecretEncryptionService(
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=");
        var server = new OutlineServer
        {
            Name = "Compensation Server",
            ServerUrl = "https://compensation.example.test",
            NormalizedServerUrl = "https://compensation.example.test",
            ManagementApiKeyEncrypted = encryption.Encrypt("management-secret")
        };

        await using (var seedDb = CreateDb(databaseName))
        {
            seedDb.OutlineServers.Add(server);
            await seedDb.SaveChangesAsync();
        }

        var fakeClient = new CompensationClient();
        await using var failingDb = CreateDb(databaseName, new FailSaveChangesInterceptor());
        var controller = new OutlineServersController(
            failingDb,
            encryption,
            fakeClient,
            NullLogger<OutlineServersController>.Instance);

        var result = await controller.CreateAccessKey(
            server.Id,
            new CreateAccessKeyRequest("Temporary"),
            CancellationToken.None);

        var response = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(500, response.StatusCode);
        Assert.Equal("remote-created", fakeClient.CreatedId);
        Assert.Equal("remote-created", fakeClient.CompensatedId);
    }

    private static ApplicationDbContext CreateDb(
        string databaseName,
        SaveChangesInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName);
        if (interceptor is not null)
        {
            options.AddInterceptors(interceptor);
        }

        return new ApplicationDbContext(options.Options);
    }

    private sealed class FailSaveChangesInterceptor : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result) =>
            throw new DbUpdateException("intentional local persistence failure");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromException<InterceptionResult<int>>(
                new DbUpdateException("intentional local persistence failure"));
    }

    private sealed class CompensationClient : IOutlineManagementClient
    {
        public string? CreatedId { get; private set; }

        public string? CompensatedId { get; private set; }

        public Task<OutlineServerInfoDto> GetServerInfoAsync(Guid serverId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OutlineAccessKeyDto> CreateAccessKeyAsync(
            Guid serverId,
            OutlineAccessKeyCreateRequest request,
            CancellationToken cancellationToken = default)
        {
            CreatedId = "remote-created";
            return Task.FromResult(new OutlineAccessKeyDto(
                CreatedId,
                request.Name,
                "password-must-not-leak",
                1234,
                "method",
                "ss://sensitive-access-url"));
        }

        public Task<IReadOnlyList<OutlineAccessKeyDto>> GetAccessKeysAsync(Guid serverId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OutlineAccessKeyDto> GetAccessKeyAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAccessKeyAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default)
        {
            CompensatedId = outlineAccessKeyId;
            return Task.CompletedTask;
        }

        public Task SetAccessKeyDataLimitAsync(Guid serverId, string outlineAccessKeyId, long limitBytes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RemoveAccessKeyDataLimitAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
