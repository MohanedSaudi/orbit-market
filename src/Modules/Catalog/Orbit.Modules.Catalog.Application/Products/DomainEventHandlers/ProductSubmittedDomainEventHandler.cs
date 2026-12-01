using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.DomainEventHandlers;

internal sealed class ProductSubmittedDomainEventHandler(
    ICatalogOutbox outbox) : INotificationHandler<DomainEventNotification<ProductSubmittedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductSubmittedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ProductSubmittedDomainEvent domainEvent = notification.DomainEvent;
        ProductSubmittedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value,
            domainEvent.StoreId,
            domainEvent.CategoryId.Value,
            domainEvent.Title.Ar,
            domainEvent.Title.En);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            CatalogEventTypes.ProductSubmitted,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
