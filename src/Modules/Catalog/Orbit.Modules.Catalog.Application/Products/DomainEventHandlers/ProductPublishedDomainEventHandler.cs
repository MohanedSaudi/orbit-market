using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.DomainEventHandlers;

internal sealed class ProductPublishedDomainEventHandler(
    ICatalogOutbox outbox) : INotificationHandler<DomainEventNotification<ProductPublishedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductPublishedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ProductPublishedDomainEvent domainEvent = notification.DomainEvent;
        IReadOnlyList<PublishedVariantItem> variants =
        [
            .. domainEvent.Variants.Select(static v => new PublishedVariantItem(
                v.VariantId.Value,
                v.Sku,
                v.Title.Ar,
                v.Title.En)),
        ];

        ProductPublishedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value,
            domainEvent.StoreId,
            domainEvent.CategoryId.Value,
            domainEvent.Title.Ar,
            domainEvent.Title.En,
            variants);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            CatalogEventTypes.ProductPublished,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ProductId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
