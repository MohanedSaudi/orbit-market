using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Reactivates <see cref="Warehouse"/> records when a suspended vendor is reinstated.
/// Individual SKUs deactivated by <c>ProductUnpublished</c> remain inactive until republished.
/// </summary>
internal sealed class OnVendorReinstatedHandler(
    IWarehouseRepository warehouseRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorReinstatedHandler> logger) : IIntegrationEventHandler<VendorReinstatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorReinstatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorReinstatedIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_vendor_reinstated");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorReinstated event contained an empty StoreId.");
        }

        IReadOnlyList<Warehouse> warehouses = await warehouseRepository
            .GetByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        int reactivatedCount = 0;
        foreach (Warehouse warehouse in warehouses)
        {
            if (warehouse.Activate(timeProvider))
            {
                reactivatedCount++;
            }
        }

        activity?.SetTag("orbit.inventory.reactivated_warehouses", reactivatedCount);
        InventoryTelemetry.VendorEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
            new KeyValuePair<string, object?>("outcome", "reinstated"));
        InventoryTelemetry.VendorReinstatedProcessed(logger, context.EventId, message.StoreId, reactivatedCount);
    }
}
