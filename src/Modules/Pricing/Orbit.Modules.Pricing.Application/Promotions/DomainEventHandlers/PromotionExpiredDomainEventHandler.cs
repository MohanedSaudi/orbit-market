using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Promotions.Events;

namespace Orbit.Modules.Pricing.Application.Promotions.DomainEventHandlers;

internal sealed class PromotionExpiredDomainEventHandler(
    IPricingOutbox outbox) : INotificationHandler<DomainEventNotification<PromotionExpiredDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<PromotionExpiredDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        PromotionExpiredDomainEvent e = notification.DomainEvent;
        PromotionExpiredIntegrationEvent integrationEvent = new(
            e.EventId,
            e.OccurredAt,
            e.PromotionId.Value,
            e.StoreId,
            e.CampaignId,
            e.Name,
            e.EndedAt,
            e.TargetSkuIds);

        return outbox.EnqueueAsync(
            e.EventId,
            PricingEventTypes.PromotionExpired,
            e.Version,
            e.OccurredAt,
            e.PromotionId.Value.ToString("D"),
            aggregateVersion: 1,
            integrationEvent,
            cancellationToken);
    }
}
