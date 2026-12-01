using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;

namespace Orbit.Modules.Pricing.Application.PriceLists.DomainEventHandlers;

internal sealed class PriceChangedDomainEventHandler(
    IPricingOutbox outbox) : INotificationHandler<DomainEventNotification<PriceChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<PriceChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        PriceChangedDomainEvent e = notification.DomainEvent;
        PriceChangedIntegrationEvent integrationEvent = new(
            e.EventId,
            e.OccurredAt,
            e.PriceListId.Value,
            e.PriceEntryId.Value,
            e.StoreId,
            e.SkuId.Value,
            e.PreviousUnitPrice?.MinorUnits,
            e.NewUnitPrice.MinorUnits,
            e.NewUnitPrice.Currency.Code);

        return outbox.EnqueueAsync(
            e.EventId,
            PricingEventTypes.PriceChanged,
            e.Version,
            e.OccurredAt,
            e.PriceListId.Value.ToString(),
            aggregateVersion: 1,
            integrationEvent,
            cancellationToken);
    }
}
