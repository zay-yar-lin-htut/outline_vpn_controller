using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Infrastructure.Persistence;

/// <summary>
/// EF Core database boundary. Business entities and migrations will be added in later phases.
/// </summary>
public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options);
