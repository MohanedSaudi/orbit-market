using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.FlashSales.Events;

namespace Orbit.Modules.Inventory.Application.FlashSales.DomainEventHandlers;

internal sealed class FlashSaleConfiguredDomainEventHandler(
    ILogger<FlashSaleConfiguredDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<FlashSaleConfiguredDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<FlashSaleConfiguredDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _ = cancellationToken;

        FlashSaleConfiguredDomainEvent domainEvent = notification.DomainEvent;
        InventoryTelemetry.FlashSaleConfiguredDomainEventHandled(
            logger,
            domainEvent.FlashSaleRuleId.Value,
            domainEvent.SkuId.Value,
            domainEvent.BucketCount,
            domainEvent.MaxPerBuyer);

        return Task.CompletedTask;
    }
}
