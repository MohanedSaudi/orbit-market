using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Returns.Events;

namespace Orbit.Modules.Inventory.Application.Returns.DomainEventHandlers;

internal sealed class ItemRestockedDomainEventHandler(
    ILogger<ItemRestockedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<ItemRestockedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<ItemRestockedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _ = cancellationToken;

        ItemRestockedDomainEvent e = notification.DomainEvent;
        InventoryTelemetry.ReturnedItemRestocked(
            logger,
            e.SubOrderId,
            e.InspectionResultId.Value,
            e.StockItemId.Value,
            e.SkuId.Value,
            e.Quantity,
            e.OnHandAfter,
            e.AvailableAfter);

        return Task.CompletedTask;
    }
}
