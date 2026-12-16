using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reviews.Persistence;

internal sealed class ReviewsDbContext(
    DbContextOptions<ReviewsDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<ReviewsDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new ReviewsOutboxEventMapper())
{
    public const string SchemaName = "reviews";

    public override string Schema => SchemaName;

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<DeliveredOrderLine> DeliveredOrderLines => Set<DeliveredOrderLine>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReviewsDbContext).Assembly);
    }
}
