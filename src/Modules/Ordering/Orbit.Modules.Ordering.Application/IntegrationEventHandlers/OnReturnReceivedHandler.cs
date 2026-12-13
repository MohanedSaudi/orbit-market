using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Completes an approved <see cref="ReturnRequest"/> and marks its <see cref="SubOrder"/> as
/// <see cref="SubOrderStatus.Returned"/> when Fulfillment publishes <see cref="ReturnReceivedIntegrationEvent"/>,
/// keeping the refund completion trigger independent of Inventory's stock inspection outcome.
/// </summary>
internal sealed class OnReturnReceivedHandler(
    IReturnRequestRepository returnRequestRepository,
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnReturnReceivedHandler> logger) : IIntegrationEventHandler<ReturnReceivedIntegrationEvent>
{
    internal static readonly Guid SystemActorUserId = new("00000000-0000-0000-0000-000000000001");

    public async Task HandleAsync(
        ConsumeContext<ReturnReceivedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReturnReceivedIntegrationEvent message = context.Message;
        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.on_return_received");
        activity?.SetTag("orbit.ordering.shipment_id", message.ShipmentId);
        activity?.SetTag("orbit.ordering.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.ordering.store_id", message.StoreId);

        if (message.ShipmentId == Guid.Empty || message.SubOrderId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "ReturnReceived event has an empty ShipmentId, SubOrderId, or StoreId.");
        }

        SubOrderId subOrderId = SubOrderId.From(message.SubOrderId);
        ReturnRequest? returnRequest = await returnRequestRepository
            .GetActiveBySubOrderIdAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (returnRequest is null || returnRequest.Status != ReturnStatus.Approved)
        {
            return;
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            throw new NonRetryableIntegrationEventException($"SubOrder '{message.SubOrderId}' was not found.");
        }

        string resolutionNote = $"Return shipment {message.ShipmentId:D} received.";
        Result completeResult = returnRequest.Complete(
            SystemActorUserId,
            returnRequest.MaxRefundableAmount,
            resolutionNote,
            timeProvider);
        if (completeResult.IsFailure)
        {
            if (string.Equals(completeResult.Error.Code, ReturnErrors.AlreadyCompleted.Code, StringComparison.Ordinal))
            {
                return;
            }

            throw new NonRetryableIntegrationEventException(
                $"Failed to complete ReturnRequest '{returnRequest.Id.Value}': {completeResult.Error.Code} ({completeResult.Error.Description}).");
        }

        if (subOrder.Status != SubOrderStatus.Returned)
        {
            Result subOrderReturned = subOrder.MarkReturned(timeProvider);
            if (subOrderReturned.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Failed to mark SubOrder '{subOrder.Id.Value}' returned: {subOrderReturned.Error.Code} ({subOrderReturned.Error.Description}).");
            }
        }

        ReturnTelemetry.ReturnTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "complete"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        ReturnTelemetry.ReturnCompleted(
            logger,
            returnRequest.Id.Value,
            subOrder.Id.Value,
            returnRequest.StoreId,
            SystemActorUserId,
            returnRequest.MaxRefundableAmount.MinorUnits,
            returnRequest.Currency.Code);
    }
}
