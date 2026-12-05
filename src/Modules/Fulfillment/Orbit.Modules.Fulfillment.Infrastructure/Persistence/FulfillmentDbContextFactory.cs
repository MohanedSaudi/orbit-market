using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Orbit.Modules.Fulfillment.Infrastructure.Persistence;

internal sealed class FulfillmentDbContextFactory : IDesignTimeDbContextFactory<FulfillmentDbContext>
{
    public FulfillmentDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ORBIT_FULFILLMENT_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=orbit_design;Username=orbit_fulfillment";

        DbContextOptionsBuilder<FulfillmentDbContext> optionsBuilder = new();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", FulfillmentDbContext.SchemaName));

        return new FulfillmentDbContext(optionsBuilder.Options, TimeProvider.System);
    }
}
