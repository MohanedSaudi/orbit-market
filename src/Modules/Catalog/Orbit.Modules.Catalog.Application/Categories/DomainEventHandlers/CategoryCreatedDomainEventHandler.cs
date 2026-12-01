using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Domain.Categories.Events;

namespace Orbit.Modules.Catalog.Application.Categories.DomainEventHandlers;

internal sealed class CategoryCreatedDomainEventHandler(
    ILogger<CategoryCreatedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<CategoryCreatedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<CategoryCreatedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        CategoryCreatedDomainEvent domainEvent = notification.DomainEvent;
        CategoryTelemetry.CategoryCreatedEventHandled(logger, domainEvent.CategoryId.Value, domainEvent.Slug);
        return Task.CompletedTask;
    }
}
