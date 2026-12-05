using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;

/// <summary>
/// Consumes <see cref="OrderConfirmedIntegrationEvent"/> inside the consumer host's single EF Core transaction
/// (<c>ADR-0019</c>), materializing a <see cref="PendingShipment"/> address/store snapshot only (resolving AR-13).
/// Courier booking happens later via <c>CreateShipment</c>.
/// </summary>
internal sealed class OnOrderConfirmedHandler(
    IPendingShipmentRepository pendingShipmentRepository,
    IOrderingApi orderingApi,
    TimeProvider timeProvider,
    ILogger<OnOrderConfirmedHandler> logger) : IIntegrationEventHandler<OrderConfirmedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderConfirmedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        OrderConfirmedIntegrationEvent message = context.Message;
        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource
            .StartActivity("fulfillment.on_order_confirmed");
        activity?.SetTag("orbit.fulfillment.event_id", context.EventId);
        activity?.SetTag("orbit.fulfillment.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.fulfillment.store_id", message.StoreId);

        if (message.SubOrderId == Guid.Empty
            || message.OrderGroupId == Guid.Empty
            || message.BuyerId == Guid.Empty
            || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "OrderConfirmed event contains one or more empty identifiers.");
        }

        PendingShipment? existing = await pendingShipmentRepository
            .GetBySubOrderIdAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            string outcome = context.EventId == existing.SourceEventId
                ? "duplicate_event"
                : context.AggregateVersion <= existing.SourceAggregateVersion
                    ? "stale_version"
                    : "already_materialized";

            RecordOutcome("on_order_confirmed", outcome);
            FulfillmentApplicationTelemetry.OrderConfirmedSkipped(
                logger,
                context.EventId,
                message.SubOrderId,
                existing.Id.Value,
                outcome);
            return;
        }

        SubOrderSummaryDto? summary = await orderingApi
            .GetSubOrderSummaryAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (summary is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' was not found in Ordering while materializing PendingShipment.");
        }

        OrderAddressDto addr = summary.ShippingAddress;
        Result<ShippingAddress> addressResult = ShippingAddress.Create(
            addr.RecipientName,
            addr.Phone,
            addr.Line1,
            addr.Line2,
            addr.City,
            addr.GovernorateCode,
            addr.PostalCode,
            addr.CountryCode);
        if (addressResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' has invalid shipping address: {addressResult.Error.Description}");
        }

        Result<PendingShipment> materializeResult = PendingShipment.Materialize(
            message.SubOrderId,
            message.OrderGroupId,
            message.BuyerId,
            message.StoreId,
            addressResult.Value,
            context.EventId,
            context.AggregateVersion,
            message.OccurredAt,
            timeProvider);
        if (materializeResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to materialize PendingShipment for SubOrder '{message.SubOrderId}': {materializeResult.Error.Description}");
        }

        await pendingShipmentRepository
            .AddAsync(materializeResult.Value, cancellationToken)
            .ConfigureAwait(false);

        activity?.SetTag("orbit.fulfillment.pending_shipment_id", materializeResult.Value.Id.Value);
        RecordOutcome("on_order_confirmed", "materialized");
        FulfillmentApplicationTelemetry.PendingShipmentMaterialized(
            logger,
            materializeResult.Value.Id.Value,
            message.SubOrderId,
            message.StoreId,
            context.EventId);
    }

    private static void RecordOutcome(string operation, string outcome) =>
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
}
