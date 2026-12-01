using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.DomainEventHandlers;

internal sealed class ProductChangedDomainEventHandler(
    ICatalogOutbox outbox) : INotificationHandler<DomainEventNotification<ProductChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ProductChangedDomainEvent domainEvent = notification.DomainEvent;
        ProductChangedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value,
            domainEvent.StoreId,
            domainEvent.CategoryId.Value,
            domainEvent.Title.Ar,
            domainEvent.Title.En,
            domainEvent.Slug);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            CatalogEventTypes.ProductChanged,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
