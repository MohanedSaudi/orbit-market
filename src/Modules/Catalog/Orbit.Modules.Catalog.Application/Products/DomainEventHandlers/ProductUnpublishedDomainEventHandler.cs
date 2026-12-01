using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.DomainEventHandlers;

internal sealed class ProductUnpublishedDomainEventHandler(
    ICatalogOutbox outbox) : INotificationHandler<DomainEventNotification<ProductUnpublishedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductUnpublishedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ProductUnpublishedDomainEvent domainEvent = notification.DomainEvent;
        IReadOnlyList<Guid> variantIds = [.. domainEvent.VariantIds.Select(static id => id.Value)];

        ProductUnpublishedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value,
            domainEvent.StoreId,
            domainEvent.Reason,
            variantIds);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            CatalogEventTypes.ProductUnpublished,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
