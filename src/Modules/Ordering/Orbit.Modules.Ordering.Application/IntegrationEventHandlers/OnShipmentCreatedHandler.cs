using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="ShipmentCreatedIntegrationEvent"/> by transitioning the <see cref="SubOrder"/>
/// from <see cref="SubOrderStatus.Packed"/> to <see cref="SubOrderStatus.Shipped"/> and staging
/// <c>OrderShipped</c> via the transactional outbox.
/// </summary>
internal sealed class OnShipmentCreatedHandler(
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnShipmentCreatedHandler> logger) : IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ShipmentCreatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ShipmentCreatedIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_shipment_created");
        activity?.SetTag("orbit.ordering.shipment_id", message.ShipmentId);
        activity?.SetTag("orbit.ordering.sub_order_id", message.SubOrderId);

        if (message.ShipmentId == Guid.Empty || message.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ShipmentCreated event has an empty ShipmentId or SubOrderId.");
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(message.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            throw new NonRetryableIntegrationEventException($"SubOrder '{message.SubOrderId}' was not found.");
        }

        if (subOrder.Status is SubOrderStatus.Shipped
            or SubOrderStatus.Delivered
            or SubOrderStatus.Completed
            or SubOrderStatus.ReturnRequested
            or SubOrderStatus.Returned
            or SubOrderStatus.ReturnedToSender
            or SubOrderStatus.Refunded)
        {
            return;
        }

        Result result = subOrder.MarkShipped(message.ShipmentId, timeProvider);
        if (result.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to mark SubOrder '{subOrder.Id.Value}' shipped: {result.Error.Code} ({result.Error.Description}).");
        }

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "ship"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.SubOrderShipped(logger, subOrder.Id.Value, subOrder.StoreId, message.ShipmentId);
    }
}
