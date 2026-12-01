using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations.Events;

namespace Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;

internal sealed class StockReservedDomainEventHandler(
    IInventoryOutbox outbox) : INotificationHandler<DomainEventNotification<StockReservedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<StockReservedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        StockReservedDomainEvent domainEvent = notification.DomainEvent;
        IReadOnlyList<ReservedSkuQuantity> lines =
        [
            .. domainEvent.Lines.Select(static l => new ReservedSkuQuantity(
                l.StockItemId.Value,
                l.SkuId.Value,
                l.Quantity)),
        ];

        StockReservedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value,
            domainEvent.OrderGroupId,
            domainEvent.ExpiresAt,
            lines);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.StockReserved,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ReservationId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
