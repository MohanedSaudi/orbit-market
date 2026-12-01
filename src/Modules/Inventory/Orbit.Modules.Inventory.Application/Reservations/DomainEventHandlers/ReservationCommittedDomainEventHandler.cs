using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations.Events;

namespace Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;

internal sealed class ReservationCommittedDomainEventHandler(
    IInventoryOutbox outbox) : INotificationHandler<DomainEventNotification<ReservationCommittedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ReservationCommittedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ReservationCommittedDomainEvent domainEvent = notification.DomainEvent;
        ReservationCommittedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value,
            domainEvent.OrderGroupId);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.ReservationCommitted,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
