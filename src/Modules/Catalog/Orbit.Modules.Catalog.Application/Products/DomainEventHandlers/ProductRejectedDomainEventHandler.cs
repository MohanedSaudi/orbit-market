using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.DomainEventHandlers;

internal sealed class ProductRejectedDomainEventHandler(
    ICatalogOutbox outbox) : INotificationHandler<DomainEventNotification<ProductRejectedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductRejectedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ProductRejectedDomainEvent domainEvent = notification.DomainEvent;
        ProductRejectedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value,
            domainEvent.StoreId,
            domainEvent.ReviewerUserId,
            domainEvent.Reason);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            CatalogEventTypes.ProductRejected,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
