using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.Tests;

public sealed class ReviewsDbContextModelTests
{
    [Fact]
    public void Model_ConfiguresReviewsSchema_InboxOutbox_UniqueOrderLine_AndXminConcurrency()
    {
        DbContextOptions<ReviewsDbContext> options = new DbContextOptionsBuilder<ReviewsDbContext>()
            .UseNpgsql("Host=localhost;Database=orbit_reviews_model_test")
            .Options;

        using ReviewsDbContext dbContext = new(options, TimeProvider.System);
        IModel model = dbContext.Model;

        Assert.Equal("reviews", model.GetDefaultSchema());
        Assert.NotNull(model.FindEntityType(typeof(InboxMessage)));
        Assert.NotNull(model.FindEntityType(typeof(OutboxMessage)));

        IEntityType? reviewEntity = model.FindEntityType(typeof(Review));
        IEntityType? deliveredLineEntity = model.FindEntityType(typeof(DeliveredOrderLine));

        Assert.NotNull(reviewEntity);
        Assert.NotNull(deliveredLineEntity);
        Assert.Equal("reviews", reviewEntity.GetTableName());
        Assert.Equal("delivered_order_lines", deliveredLineEntity.GetTableName());

        IProperty? xmin = reviewEntity.FindProperty("xmin");
        Assert.NotNull(xmin);
        Assert.True(xmin.IsConcurrencyToken);

        IIndex? orderLineUniqueIndex = reviewEntity.GetIndexes()
            .FirstOrDefault(i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(["OrderLineId"]));
        Assert.NotNull(orderLineUniqueIndex);
        Assert.False(dbContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public void OutboxMapper_MapsAllReviewDomainEvents_ToStableContractsNames()
    {
        ReviewsOutboxEventMapper mapper = new();
        DateTimeOffset now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        Guid id = Guid.CreateVersion7(now);

        OutboxEventDescriptor? submitted = mapper.Map(new ReviewSubmittedDomainEvent(id, now, id, id, id, id, 5));
        OutboxEventDescriptor? published = mapper.Map(new ReviewPublishedDomainEvent(id, now, id, id, id, 5));
        OutboxEventDescriptor? rejected = mapper.Map(new ReviewRejectedDomainEvent(id, now, id, id, id, "Spam"));

        Assert.NotNull(submitted);
        Assert.Equal(ReviewEventTypes.ReviewSubmitted, submitted.EventType);
        Assert.IsType<ReviewSubmittedIntegrationEvent>(submitted.Payload);

        Assert.NotNull(published);
        Assert.Equal(ReviewEventTypes.ReviewPublished, published.EventType);
        Assert.IsType<ReviewPublishedIntegrationEvent>(published.Payload);

        Assert.NotNull(rejected);
        Assert.Equal(ReviewEventTypes.ReviewRejected, rejected.EventType);
        Assert.IsType<ReviewRejectedIntegrationEvent>(rejected.Payload);
    }
}
