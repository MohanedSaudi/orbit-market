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

    public DbSet<DailyPromoRedemptionRecord> DailyPromoRedemptions => Set<DailyPromoRedemptionRecord>();

    public DbSet<DailyReviewSummaryRecord> DailyReviewSummaries => Set<DailyReviewSummaryRecord>();

    public DbSet<DailyAdCampaignMetricsRecord> DailyAdCampaignMetrics => Set<DailyAdCampaignMetricsRecord>();

    public DbSet<DailyAdPlacementExpiryRecord> DailyAdPlacementExpiries => Set<DailyAdPlacementExpiryRecord>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportingDbContext).Assembly);
    }
}
