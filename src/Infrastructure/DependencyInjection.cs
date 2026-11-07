using CentralVpnController.Application.Security;
using CentralVpnController.Application.Outline;
using CentralVpnController.Infrastructure.Outline;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using CentralVpnController.Infrastructure.Expiration;
using CentralVpnController.Infrastructure.Usage;
using CentralVpnController.Infrastructure.Synchronization;

namespace CentralVpnController.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 0))));

        services.AddMemoryCache();
        services.AddSingleton<IApiKeySecretService, ApiKeySecretService>();
        services.AddSingleton<ISecretEncryptionService>(serviceProvider =>
            new AesGcmSecretEncryptionService(configuration["Security:SecretEncryptionKey"]));
        services.AddHttpClient("OutlineManagementApi", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = OutlineCertificatePin.Validate
        });
        services.AddScoped<IOutlineManagementClient, OutlineManagementClient>();
        services.AddSingleton(TimeProvider.System);
        services.Configure<AccessKeyExpirationOptions>(configuration.GetSection(AccessKeyExpirationOptions.SectionName));
        services.AddSingleton<AccessKeyExpirationService>();
        services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<AccessKeyExpirationService>());
        services.Configure<UsageTrackingOptions>(configuration.GetSection(UsageTrackingOptions.SectionName));
        services.AddScoped<UsageTrackingService>();
        services.AddScoped<AccessKeySynchronizationService>();
        services.Configure<DailyUsageSyncOptions>(configuration.GetSection(DailyUsageSyncOptions.SectionName));
        services.AddSingleton<DailyUsageSyncWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<DailyUsageSyncWorker>());

        return services;
    }
}
