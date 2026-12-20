using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Fraud;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdsDbContext(
    DbContextOptions<AdsDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<AdsDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new AdsOutboxEventMapper())
{
    public const string SchemaName = "ads";

    public override string Schema => SchemaName;

    public DbSet<AdWallet> AdWallets => Set<AdWallet>();

    public DbSet<WalletEntry> WalletEntries => Set<WalletEntry>();

    public DbSet<PlacementSlot> PlacementSlots => Set<PlacementSlot>();

    public DbSet<PlacementBooking> PlacementBookings => Set<PlacementBooking>();

    public DbSet<Campaign> Campaigns => Set<Campaign>();

    public DbSet<AdClick> AdClicks => Set<AdClick>();

    public DbSet<ClickDedupKey> ClickDedupKeys => Set<ClickDedupKey>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new IdempotencyRecordConfiguration(SchemaName));
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AdsDbContext).Assembly);
    }
}
