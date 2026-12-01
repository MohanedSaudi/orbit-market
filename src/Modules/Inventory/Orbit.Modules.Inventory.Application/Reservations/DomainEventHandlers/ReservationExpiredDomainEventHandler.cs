using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations.Events;

namespace Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;

internal sealed class ReservationExpiredDomainEventHandler(
    IInventoryOutbox outbox) : INotificationHandler<DomainEventNotification<ReservationExpiredDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ReservationExpiredDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ReservationExpiredDomainEvent domainEvent = notification.DomainEvent;
        ReservationExpiredIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value,
            domainEvent.OrderGroupId);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.ReservationExpired,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
