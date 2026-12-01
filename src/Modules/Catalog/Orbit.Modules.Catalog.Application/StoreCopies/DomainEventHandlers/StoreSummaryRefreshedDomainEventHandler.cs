using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Domain.StoreCopies.Events;

namespace Orbit.Modules.Catalog.Application.StoreCopies.DomainEventHandlers;

internal sealed class StoreSummaryRefreshedDomainEventHandler(
    ILogger<StoreSummaryRefreshedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<StoreSummaryRefreshedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<StoreSummaryRefreshedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        StoreSummaryRefreshedDomainEvent domainEvent = notification.DomainEvent;
        StoreSummaryTelemetry.StoreSummaryRefreshedEventHandled(logger, domainEvent.StoreId.Value, domainEvent.IsActive);
        return Task.CompletedTask;
    }
}
