using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Orbit.Modules.Identity.Infrastructure.Persistence;

internal sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ORBIT_IDENTITY_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=orbit_design;Username=orbit_identity";

        DbContextOptionsBuilder<IdentityDbContext> optionsBuilder = new();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", IdentityDbContext.SchemaName));

        return new IdentityDbContext(optionsBuilder.Options, TimeProvider.System);
    }
}
