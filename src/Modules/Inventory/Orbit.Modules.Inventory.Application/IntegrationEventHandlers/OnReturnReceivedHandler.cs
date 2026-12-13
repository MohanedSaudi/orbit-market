using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Returns;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Records a pending <see cref="InspectionResult"/> when Fulfillment publishes
/// <see cref="ReturnReceivedIntegrationEvent"/> inside the consumer's EF Core transaction.
/// </summary>
internal sealed class OnReturnReceivedHandler(
    IReturnInspectionRepository returnInspectionRepository,
    TimeProvider timeProvider,
    ILogger<OnReturnReceivedHandler> logger) : IIntegrationEventHandler<ReturnReceivedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReturnReceivedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReturnReceivedIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_return_received");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.shipment_id", message.ShipmentId);
        activity?.SetTag("orbit.inventory.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);

        if (message.ShipmentId == Guid.Empty || message.SubOrderId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "ReturnReceived event has an empty ShipmentId, SubOrderId, or StoreId.");
        }

        if (await returnInspectionRepository.ExistsForShipmentAsync(message.ShipmentId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        InspectionResult? existing = await returnInspectionRepository
            .GetBySubOrderIdAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return;
        }

        Result<InspectionResult> created = InspectionResult.RecordReceived(
            message.ShipmentId,
            message.SubOrderId,
            message.StoreId,
            message.ReceivedAt,
            timeProvider);
        if (created.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to record received return for SubOrder '{message.SubOrderId}': {created.Error.Code}.");
        }

        returnInspectionRepository.Add(created.Value);

        InventoryTelemetry.ReturnReceivedRecorded(
            logger,
            context.EventId,
            message.ShipmentId,
            message.SubOrderId,
            message.StoreId,
            created.Value.Id.Value);
    }
}
