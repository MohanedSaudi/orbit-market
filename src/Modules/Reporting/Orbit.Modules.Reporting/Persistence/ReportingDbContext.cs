using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Persistence;

internal sealed class ReportingDbContext(
    DbContextOptions<ReportingDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<ReportingDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper)
{
    public const string SchemaName = "reporting";

    public override string Schema => SchemaName;

    public DbSet<DailyVendorSalesRecord> DailyVendorSales => Set<DailyVendorSalesRecord>();

    public DbSet<DailyFunnelRecord> DailyFunnels => Set<DailyFunnelRecord>();

    public DbSet<DailyGmvRecord> DailyGmv => Set<DailyGmvRecord>();

    public DbSet<DailyTakeRateRecord> DailyTakeRates => Set<DailyTakeRateRecord>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportingDbContext).Assembly);
    }
}
