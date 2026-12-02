using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Domain.Categories.Events;

namespace Orbit.Modules.Catalog.Application.Categories.DomainEventHandlers;

internal sealed class CategoryCreatedDomainEventHandler(
    IListingCacheInvalidator cacheInvalidator,
    ILogger<CategoryCreatedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<CategoryCreatedDomainEvent>>
{
    public async Task HandleAsync(
        DomainEventNotification<CategoryCreatedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        CategoryCreatedDomainEvent domainEvent = notification.DomainEvent;
        await cacheInvalidator
            .InvalidateTagsAsync([ListingCacheTags.CategoryTree], cancellationToken)
            .ConfigureAwait(false);
        CategoryTelemetry.CategoryCreatedEventHandled(logger, domainEvent.CategoryId.Value, domainEvent.Slug);
    }
}
