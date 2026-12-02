using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed class ListingCacheInvalidationEventHandler(
    IListingCacheInvalidator invalidator)
    : INotificationHandler<DomainEventNotification<ProductPublishedDomainEvent>>,
      INotificationHandler<DomainEventNotification<ProductUnpublishedDomainEvent>>,
      INotificationHandler<DomainEventNotification<ProductChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ProductPublishedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ProductPublishedDomainEvent e = notification.DomainEvent;
        return invalidator.InvalidateProductAsync(e.ProductId.Value, e.StoreId, e.CategoryId.Value, cancellationToken);
    }

    public Task HandleAsync(
        DomainEventNotification<ProductUnpublishedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ProductUnpublishedDomainEvent e = notification.DomainEvent;
        return invalidator.InvalidateProductAsync(e.ProductId.Value, e.StoreId, categoryId: null, cancellationToken);
    }

    public Task HandleAsync(
        DomainEventNotification<ProductChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ProductChangedDomainEvent e = notification.DomainEvent;
        return invalidator.InvalidateProductAsync(e.ProductId.Value, e.StoreId, e.CategoryId.Value, cancellationToken);
    }
}
