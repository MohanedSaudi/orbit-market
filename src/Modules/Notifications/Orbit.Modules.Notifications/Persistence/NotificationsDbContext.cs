using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Notifications.Persistence;

internal sealed class NotificationsDbContext(
    DbContextOptions<NotificationsDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<NotificationsDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper)
{
    public const string SchemaName = "notifications";

    public override string Schema => SchemaName;

    public DbSet<NotificationRequest> NotificationRequests => Set<NotificationRequest>();

    public DbSet<Template> Templates => Set<Template>();

    public DbSet<Preference> Preferences => Set<Preference>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);
    }
}
