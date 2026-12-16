using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Reviews.Persistence;

internal sealed class ReviewsOutboxEventMapper : IOutboxEventMapper
{
    private static readonly OutboxEventMapper Inner = new OutboxEventMapper()
        .Map<ReviewSubmittedDomainEvent>(
            ReviewEventTypes.ReviewSubmitted,
            e => new ReviewSubmittedIntegrationEvent(
                e.EventId,
                e.OccurredAt,
                e.ReviewId,
                e.ProductId,
                e.StoreId,
                e.BuyerId,
                e.Rating))
        .Map<ReviewPublishedDomainEvent>(
            ReviewEventTypes.ReviewPublished,
            e => new ReviewPublishedIntegrationEvent(
                e.EventId,
                e.OccurredAt,
                e.ReviewId,
                e.ProductId,
                e.StoreId,
                e.Rating))
        .Map<ReviewRejectedDomainEvent>(
            ReviewEventTypes.ReviewRejected,
            e => new ReviewRejectedIntegrationEvent(
                e.EventId,
                e.OccurredAt,
                e.ReviewId,
                e.ProductId,
                e.BuyerId,
                e.Reason));

    public OutboxEventDescriptor? Map(IDomainEvent domainEvent) => Inner.Map(domainEvent);
}
