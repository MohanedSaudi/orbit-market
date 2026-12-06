using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Orbit.Modules.Reporting.Persistence;

internal sealed class ReportingDbContextFactory : IDesignTimeDbContextFactory<ReportingDbContext>
{
    public ReportingDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ORBIT_REPORTING_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=orbit_design;Username=orbit_reporting";

        DbContextOptionsBuilder<ReportingDbContext> optionsBuilder = new();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", ReportingDbContext.SchemaName));

        return new ReportingDbContext(optionsBuilder.Options, TimeProvider.System);
    }
}
