using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

        services.AddSingleton<IApiKeySecretService, ApiKeySecretService>();
        services.AddSingleton<ISecretEncryptionService>(serviceProvider =>
            new AesGcmSecretEncryptionService(configuration["Security:SecretEncryptionKey"]));

        return services;
    }
}
