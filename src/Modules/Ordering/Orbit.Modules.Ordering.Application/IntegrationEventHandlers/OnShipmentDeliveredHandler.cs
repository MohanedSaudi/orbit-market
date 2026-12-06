using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="ShipmentDeliveredIntegrationEvent"/> by transitioning the <see cref="SubOrder"/>
/// to <see cref="SubOrderStatus.Delivered"/> and opening its deterministic 14-day return window via
/// <see cref="TimeProvider"/>.
/// </summary>
internal sealed class OnShipmentDeliveredHandler(
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnShipmentDeliveredHandler> logger) : IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ShipmentDeliveredIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ShipmentDeliveredIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_shipment_delivered");
        activity?.SetTag("orbit.ordering.shipment_id", message.ShipmentId);
        activity?.SetTag("orbit.ordering.sub_order_id", message.SubOrderId);

        if (message.ShipmentId == Guid.Empty || message.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ShipmentDelivered event has an empty ShipmentId or SubOrderId.");
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(message.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            throw new NonRetryableIntegrationEventException($"SubOrder '{message.SubOrderId}' was not found.");
        }

        if (subOrder.Status is SubOrderStatus.Delivered
            or SubOrderStatus.Completed
            or SubOrderStatus.ReturnRequested
            or SubOrderStatus.Returned)
        {
            return;
        }

        if (subOrder.Status == SubOrderStatus.Packed)
        {
            throw new InvalidOperationException(
                $"SubOrder '{subOrder.Id.Value}' is still Packed; retrying ShipmentDelivered until ShipmentCreated is processed.");
        }

        Result result = subOrder.MarkDelivered(timeProvider);
        if (result.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to mark SubOrder '{subOrder.Id.Value}' delivered: {result.Error.Code} ({result.Error.Description}).");
        }

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "deliver"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.SubOrderDelivered(
            logger,
            subOrder.Id.Value,
            subOrder.StoreId,
            subOrder.ReturnWindowClosesAt!.Value);
    }
}
