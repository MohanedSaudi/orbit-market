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
/// Consumes <see cref="ReturnApprovedIntegrationEvent"/> inside the consumer host's EF Core transaction,
/// booking a return shipment and buyer label via the courier ACL and raising <c>ReturnShipmentCreated</c>.
/// </summary>
internal sealed class OnReturnApprovedHandler(
    IPendingShipmentRepository pendingShipmentRepository,
    IShipmentRepository shipmentRepository,
    IOrderingApi orderingApi,
    ICourierGatewayFactory courierGatewayFactory,
    TimeProvider timeProvider,
    ILogger<OnReturnApprovedHandler> logger) : IIntegrationEventHandler<ReturnApprovedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReturnApprovedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReturnApprovedIntegrationEvent message = context.Message;
        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource
            .StartActivity("fulfillment.on_return_approved");
        activity?.SetTag("orbit.fulfillment.event_id", context.EventId);
        activity?.SetTag("orbit.fulfillment.return_request_id", message.ReturnRequestId);
        activity?.SetTag("orbit.fulfillment.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.fulfillment.store_id", message.StoreId);

        if (message.ReturnRequestId == Guid.Empty
            || message.SubOrderId == Guid.Empty
            || message.BuyerId == Guid.Empty
            || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "ReturnApproved event contains one or more empty identifiers.");
        }

        Shipment? existing = await shipmentRepository
            .GetBySubOrderIdAsync(message.SubOrderId, ShipmentDirection.Return, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            RecordOutcome("on_return_approved", "already_created");
            FulfillmentApplicationTelemetry.ReturnApprovedSkipped(
                logger,
                context.EventId,
                message.SubOrderId,
                existing.Id.Value);
            return;
        }

        CourierAddress? pickupAddress = await ResolvePickupAddressAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (pickupAddress is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' has no shipping address available to book a return shipment.");
        }

        CourierBookingRequest bookingRequest = new(
            message.SubOrderId,
            message.StoreId,
            CarrierCode: null,
            pickupAddress,
            IdempotencyKey: $"return-shipment:{message.SubOrderId:D}",
            IsReturn: true);

        Result<CourierBookingResult> booking = await courierGatewayFactory
            .CreateShipmentAsync(bookingRequest, cancellationToken)
            .ConfigureAwait(false);
        if (booking.IsFailure)
        {
            RecordOutcome("on_return_approved", "courier_failed");
            if (booking.Error.Type == ErrorType.Validation)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Courier rejected return booking for SubOrder '{message.SubOrderId}': {booking.Error.Description}");
            }

            throw new InvalidOperationException(
                $"Transient courier failure booking return for SubOrder '{message.SubOrderId}': {booking.Error.Code} - {booking.Error.Description}");
        }

        Result<TrackingNumber> trackingResult = TrackingNumber.Create(booking.Value.CarrierCode, booking.Value.TrackingNumber);
        if (trackingResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Courier returned invalid tracking number for SubOrder '{message.SubOrderId}': {trackingResult.Error.Description}");
        }

        Result<Shipment> shipmentResult = Shipment.CreateReturn(
            message.SubOrderId,
            message.StoreId,
            trackingResult.Value,
            timeProvider);
        if (shipmentResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to create return shipment for SubOrder '{message.SubOrderId}': {shipmentResult.Error.Description}");
        }

        Shipment shipment = shipmentResult.Value;
        await shipmentRepository.AddAsync(shipment, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.fulfillment.shipment_id", shipment.Id.Value);
        activity?.SetTag("orbit.fulfillment.carrier", shipment.TrackingNumber.CarrierCode);
        RecordOutcome("on_return_approved", "created");
        FulfillmentApplicationTelemetry.ReturnShipmentCreated(
            logger,
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.TrackingNumber.CarrierCode,
            booking.Value.IsManualFallback);
    }

    private async Task<CourierAddress?> ResolvePickupAddressAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        PendingShipment? pending = await pendingShipmentRepository
            .GetBySubOrderIdAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (pending is not null)
        {
            ShippingAddress addr = pending.ShippingAddress;
            return new CourierAddress(
                addr.RecipientName,
                addr.Phone,
                addr.Line1,
                addr.Line2,
                addr.City,
                addr.GovernorateCode,
                addr.PostalCode,
                addr.CountryCode);
        }

        SubOrderSummaryDto? summary = await orderingApi
            .GetSubOrderSummaryAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (summary is null)
        {
            return null;
        }

        OrderAddressDto dto = summary.ShippingAddress;
        return new CourierAddress(
            dto.RecipientName,
            dto.Phone,
            dto.Line1,
            dto.Line2,
            dto.City,
            dto.GovernorateCode,
            dto.PostalCode,
            dto.CountryCode);
    }

    private static void RecordOutcome(string operation, string outcome) =>
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
}
