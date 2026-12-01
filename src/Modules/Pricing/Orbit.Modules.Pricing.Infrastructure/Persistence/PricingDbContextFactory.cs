using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Orbit.Modules.Pricing.Infrastructure.Persistence;

internal sealed class PricingDbContextFactory : IDesignTimeDbContextFactory<PricingDbContext>
{
    public PricingDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ORBIT_PRICING_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=orbit_design;Username=orbit_pricing";

        DbContextOptionsBuilder<PricingDbContext> optionsBuilder = new();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PricingDbContext.SchemaName));

        return new PricingDbContext(optionsBuilder.Options, TimeProvider.System);
    }
}
