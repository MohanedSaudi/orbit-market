using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Returns.Events;

namespace Orbit.Modules.Inventory.Application.Returns.DomainEventHandlers;

internal sealed class ItemMarkedDamagedDomainEventHandler(
    ILogger<ItemMarkedDamagedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<ItemMarkedDamagedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ItemMarkedDamagedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _ = cancellationToken;

        ItemMarkedDamagedDomainEvent e = notification.DomainEvent;
        InventoryTelemetry.ReturnedItemMarkedDamaged(
            logger,
            e.SubOrderId,
            e.InspectionResultId.Value,
            e.DamagedStockEntryId.Value,
            e.StockItemId.Value,
            e.SkuId.Value,
            e.Quantity);

        return Task.CompletedTask;
    }
}
