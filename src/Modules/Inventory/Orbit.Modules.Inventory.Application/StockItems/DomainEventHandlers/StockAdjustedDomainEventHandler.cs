using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Application.StockItems.DomainEventHandlers;

internal sealed class StockAdjustedDomainEventHandler(
    IInventoryOutbox outbox) : INotificationHandler<DomainEventNotification<StockAdjustedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<StockAdjustedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        StockAdjustedDomainEvent domainEvent = notification.DomainEvent;
        StockAdjustedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StockItemId.Value,
            domainEvent.StoreId,
            domainEvent.SkuId.Value,
            domainEvent.Delta,
            domainEvent.OnHandAfter,
            domainEvent.AvailableAfter,
            domainEvent.Reason.ToString());

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.StockAdjusted,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StockItemId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
