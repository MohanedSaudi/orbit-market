using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations.Events;

namespace Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;

internal sealed class ReservationReleasedDomainEventHandler(
    IInventoryOutbox outbox) : INotificationHandler<DomainEventNotification<ReservationReleasedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ReservationReleasedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ReservationReleasedDomainEvent domainEvent = notification.DomainEvent;
        ReservationReleasedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value,
            domainEvent.OrderGroupId,
            domainEvent.Reason);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.ReservationReleased,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
