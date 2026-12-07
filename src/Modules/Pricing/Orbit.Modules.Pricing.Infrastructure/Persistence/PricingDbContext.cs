using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Messaging;

namespace Orbit.Modules.Pricing.Infrastructure.Persistence;

internal sealed class PricingDbContext(
    DbContextOptions<PricingDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<PricingDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new PricingOutboxEventMapper())
{
    public const string SchemaName = "pricing";

    public override string Schema => SchemaName;

    public DbSet<PriceList> PriceLists => Set<PriceList>();

    public DbSet<PriceEntry> PriceEntries => Set<PriceEntry>();

    public DbSet<Coupon> Coupons => Set<Coupon>();

    public DbSet<CouponUserUsage> CouponUserUsages => Set<CouponUserUsage>();

    public DbSet<CouponRedemption> CouponRedemptions => Set<CouponRedemption>();

    public DbSet<Promotion> Promotions => Set<Promotion>();

    public DbSet<PlatformCampaign> PlatformCampaigns => Set<PlatformCampaign>();

    public DbSet<PromotionBudgetUsage> PromotionBudgetUsages => Set<PromotionBudgetUsage>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PricingDbContext).Assembly);
    }
}
