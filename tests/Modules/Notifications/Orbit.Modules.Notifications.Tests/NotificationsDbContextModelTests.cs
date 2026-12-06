using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Persistence;

namespace Orbit.Modules.Notifications.Tests;

public sealed class NotificationsDbContextModelTests
{
    [Fact]
    public void Model_ConfiguresNotificationsSchema_InboxOutbox_UniqueEventChannel_AndXmin()
    {
        DbContextOptions<NotificationsDbContext> options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql("Host=localhost;Database=orbit_model_test")
            .Options;

        using NotificationsDbContext dbContext = new(options, TimeProvider.System);
        IModel model = dbContext.Model;

        Assert.Equal("notifications", model.GetDefaultSchema());

        IEntityType? inboxType = model.FindEntityType(typeof(InboxMessage));
        IEntityType? outboxType = model.FindEntityType(typeof(OutboxMessage));
        IEntityType? requestType = model.FindEntityType(typeof(NotificationRequest));
        IEntityType? templateType = model.FindEntityType(typeof(Template));
        IEntityType? preferenceType = model.FindEntityType(typeof(Preference));

        Assert.NotNull(inboxType);
        Assert.NotNull(outboxType);
        Assert.NotNull(requestType);
        Assert.NotNull(templateType);
        Assert.NotNull(preferenceType);

        Assert.Contains(
            requestType.GetIndexes(),
            idx => idx.IsUnique && idx.Properties.Select(p => p.Name).SequenceEqual(["SourceEventId", "Channel"]));

        IProperty? xmin = requestType.FindProperty("xmin");
        Assert.NotNull(xmin);
        Assert.True(xmin.IsConcurrencyToken);

        IProperty? createdAt = requestType.FindProperty(nameof(NotificationRequest.CreatedAtUtc));
        Assert.NotNull(createdAt);
        Assert.Equal("timestamp with time zone", createdAt.GetColumnType());
    }
}
