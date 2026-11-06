using CentralVpnController.Domain;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Infrastructure.Persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<OutlineServer> OutlineServers => Set<OutlineServer>();

    public DbSet<OutlineAccessKey> OutlineAccessKeys => Set<OutlineAccessKey>();

    public DbSet<UserApiKey> UserApiKeys => Set<UserApiKey>();

    public DbSet<OutlineAccessKeyUsage> OutlineAccessKeyUsages => Set<OutlineAccessKeyUsage>();
    public DbSet<AccessKeyArchive> AccessKeyArchives => Set<AccessKeyArchive>();
    public DbSet<CentralEventLog> CentralEventLogs => Set<CentralEventLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.ExternalId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(200);
            entity.Property(x => x.IsActive).IsRequired();
            entity.HasIndex(x => x.ExternalId).IsUnique();
            entity.HasIndex(x => x.IsActive);
        });

        modelBuilder.Entity<ApiKey>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.KeyHash).HasMaxLength(512).IsRequired();
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.LastUsedAt).HasColumnType("datetime(6)");
            entity.HasIndex(x => x.KeyHash).IsUnique();
            entity.HasIndex(x => x.IsActive);
        });

        modelBuilder.Entity<OutlineServer>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ServerUrl).HasMaxLength(2048).IsRequired();
            entity.Property(x => x.NormalizedServerUrl).HasMaxLength(700).IsRequired();
            entity.Property(x => x.ManagementApiKeyEncrypted).HasMaxLength(4096).IsRequired();
            entity.Property(x => x.CertificateSha256).HasMaxLength(64);
            entity.Property(x => x.IsActive).IsRequired();
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.NormalizedServerUrl).IsUnique();
            entity.HasIndex(x => x.IsActive);
        });

        modelBuilder.Entity<OutlineAccessKey>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.OutlineAccessKeyId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AccessUrlEncrypted).HasMaxLength(4096).IsRequired();
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.ExpiresAt).HasColumnType("datetime(6)");
            entity.Property(x => x.DataLimitBytes).HasColumnType("bigint");
            entity.HasIndex(x => x.OutlineServerId);
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => new { x.IsActive, x.ExpiresAt });
            entity.HasIndex(x => new { x.OutlineServerId, x.OutlineAccessKeyId }).IsUnique();
            entity.HasOne(x => x.OutlineServer)
                .WithMany(x => x.AccessKeys)
                .HasForeignKey(x => x.OutlineServerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.User)
                .WithMany(x => x.OutlineAccessKeys)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserApiKey>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.HasIndex(x => new { x.UserId, x.ApiKeyId }).IsUnique();
            entity.HasIndex(x => x.ApiKeyId);

            entity.HasOne(x => x.User)
                .WithMany(x => x.UserApiKeys)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ApiKey)
                .WithMany(x => x.UserApiKeys)
                .HasForeignKey(x => x.ApiKeyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OutlineAccessKeyUsage>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.TotalBytesTransferred).HasColumnType("bigint").IsRequired();
            entity.Property(x => x.TodayBytesTransferred).HasColumnType("bigint").IsRequired();
            entity.Property(x => x.TodayUsage).HasColumnType("bigint").IsRequired();
            entity.HasIndex(x => x.OutlineAccessKeyId)
                .HasDatabaseName("IX_OutlineAccessKeyUsage_OutlineAccessKeyId");
            entity.HasOne(x => x.OutlineAccessKey)
                .WithMany()
                .HasForeignKey(x => x.OutlineAccessKeyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccessKeyArchive>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.OutlineAccessKeyId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.KeyName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(100).IsRequired();
            entity.Property(x => x.JsonPayload).HasColumnType("longtext").IsRequired();
            entity.HasIndex(x => new { x.OutlineServerId, x.CreatedAt });
        });

        modelBuilder.Entity<CentralEventLog>(entity =>
        {
            ConfigureBaseEntity(entity);
            entity.Property(x => x.Level).HasMaxLength(20).IsRequired();
            entity.Property(x => x.EventType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            entity.HasIndex(x => x.CreatedAt);
        });

        base.OnModelCreating(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyAuditTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyAuditTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static void ConfigureBaseEntity<TEntity>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity> entity)
        where TEntity : BaseEntity
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id)
            .HasColumnType("char(36)")
            .ValueGeneratedNever();
        entity.Property(x => x.CreatedAt).HasColumnType("datetime(6)").IsRequired();
        entity.Property(x => x.UpdatedAt).HasColumnType("datetime(6)").IsRequired();
    }

    private void ApplyAuditTimestamps()
    {
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.Id == Guid.Empty)
                {
                    entry.Entity.Id = Guid.NewGuid();
                }

                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(x => x.CreatedAt).IsModified = false;
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
