using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Application.StockItems.DomainEventHandlers;

internal sealed class StockLowDomainEventHandler(
    IInventoryOutbox outbox,
    ILogger<StockLowDomainEventHandler>? logger = null) : INotificationHandler<DomainEventNotification<StockLowDomainEvent>>
{
    public async Task HandleAsync(
        DomainEventNotification<StockLowDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        StockLowDomainEvent domainEvent = notification.DomainEvent;
        StockLowIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StockItemId.Value,
            domainEvent.StoreId,
            domainEvent.SkuId.Value,
            domainEvent.Available,
            domainEvent.Threshold);

        await outbox.EnqueueAsync(
            domainEvent.EventId,
            InventoryEventTypes.StockLow,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StockItemId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken).ConfigureAwait(false);

        InventoryTelemetry.StockLowAlerts.Add(1);
        if (logger is not null)
        {
            InventoryTelemetry.StockLowAlertRaised(
                logger,
                domainEvent.StockItemId.Value,
                domainEvent.StoreId,
                domainEvent.SkuId.Value,
                domainEvent.Available,
                domainEvent.Threshold);
        }
    }
}
