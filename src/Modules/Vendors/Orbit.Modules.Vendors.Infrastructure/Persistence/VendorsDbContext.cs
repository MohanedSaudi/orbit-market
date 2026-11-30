using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence;

internal sealed class VendorsDbContext(
    DbContextOptions<VendorsDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<VendorsDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper)
{
    public const string SchemaName = "vendors";

    public override string Schema => SchemaName;

    public DbSet<VendorApplication> VendorApplications => Set<VendorApplication>();

    public DbSet<Store> Stores => Set<Store>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VendorsDbContext).Assembly);
    }
}
