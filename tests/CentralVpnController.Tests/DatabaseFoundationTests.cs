using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Tests;

public sealed class DatabaseFoundationTests
{
    [Fact]
    public async Task SaveChanges_sets_and_updates_utc_audit_timestamps()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var db = new ApplicationDbContext(options);
        var user = new User { ExternalId = "external-1", DisplayName = "Test User" };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        var createdAt = user.CreatedAt;
        Assert.Equal(DateTimeKind.Utc, createdAt.Kind);
        Assert.Equal(DateTimeKind.Utc, user.UpdatedAt.Kind);
        Assert.Equal(createdAt, user.UpdatedAt);

        user.DisplayName = "Updated User";
        await db.SaveChangesAsync();

        Assert.Equal(createdAt, user.CreatedAt);
        Assert.True(user.UpdatedAt >= createdAt);
        Assert.Equal(DateTimeKind.Utc, user.UpdatedAt.Kind);
    }

    [Fact]
    public void UserApiKey_has_unique_relationship_index_and_restrictive_foreign_keys()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var db = new ApplicationDbContext(options);
        var entity = db.Model.FindEntityType(typeof(UserApiKey))!;
        var uniqueIndex = entity.GetIndexes()
            .Single(index => index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(UserApiKey.UserId), nameof(UserApiKey.ApiKeyId) }));

        Assert.True(uniqueIndex.IsUnique);
        Assert.All(entity.GetForeignKeys(), foreignKey =>
            Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
    }
}
