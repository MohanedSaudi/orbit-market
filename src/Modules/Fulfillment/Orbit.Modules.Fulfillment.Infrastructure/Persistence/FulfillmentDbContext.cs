using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;

namespace Orbit.Modules.Fulfillment.Infrastructure.Persistence;

internal sealed class FulfillmentDbContext(
    DbContextOptions<FulfillmentDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<FulfillmentDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new FulfillmentOutboxEventMapper())
{
    public const string SchemaName = "fulfillment";

    public override string Schema => SchemaName;

    public DbSet<Shipment> Shipments => Set<Shipment>();

    public DbSet<ShipmentTrackingEvent> ShipmentTrackingEvents => Set<ShipmentTrackingEvent>();

    public DbSet<PendingShipment> PendingShipments => Set<PendingShipment>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FulfillmentDbContext).Assembly);
    }
}
