using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Infrastructure.Messaging;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence;

internal sealed class OrderingDbContext(
    DbContextOptions<OrderingDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<OrderingDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new OrderingOutboxEventMapper())
{
    public const string SchemaName = "ordering";

    public override string Schema => SchemaName;

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<CartItem> CartItems => Set<CartItem>();

    public DbSet<OrderGroup> OrderGroups => Set<OrderGroup>();

    public DbSet<SubOrder> SubOrders => Set<SubOrder>();

    public DbSet<OrderLine> OrderLines => Set<OrderLine>();

    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();

    public DbSet<VendorStoreStatus> VendorStoreStatuses => Set<VendorStoreStatus>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new IdempotencyRecordConfiguration(SchemaName));
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OrderingDbContext).Assembly);
    }
}
