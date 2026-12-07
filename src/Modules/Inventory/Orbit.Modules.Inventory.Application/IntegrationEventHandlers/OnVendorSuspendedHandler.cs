using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Deactivates all <see cref="Warehouse"/> records for a suspended vendor store to block new reservations immediately.
/// </summary>
internal sealed class OnVendorSuspendedHandler(
    IWarehouseRepository warehouseRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorSuspendedHandler> logger) : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorSuspendedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorSuspendedIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_vendor_suspended");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorSuspended event contained an empty StoreId.");
        }

        IReadOnlyList<Warehouse> warehouses = await warehouseRepository
            .GetByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        int deactivatedCount = 0;
        foreach (Warehouse warehouse in warehouses)
        {
            if (warehouse.Deactivate(timeProvider))
            {
                deactivatedCount++;
            }
        }

        activity?.SetTag("orbit.inventory.deactivated_warehouses", deactivatedCount);
        InventoryTelemetry.VendorEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
            new KeyValuePair<string, object?>("outcome", "suspended"));
        InventoryTelemetry.VendorSuspendedProcessed(logger, context.EventId, message.StoreId, deactivatedCount);
    }
}
