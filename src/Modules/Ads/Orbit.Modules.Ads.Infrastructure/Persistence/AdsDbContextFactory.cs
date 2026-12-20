using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdsDbContextFactory : IDesignTimeDbContextFactory<AdsDbContext>
{
    public AdsDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ORBIT_ADS_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=orbit_design;Username=orbit_ads";

        DbContextOptionsBuilder<AdsDbContext> optionsBuilder = new();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", AdsDbContext.SchemaName));

        return new AdsDbContext(optionsBuilder.Options, TimeProvider.System);
    }
}
