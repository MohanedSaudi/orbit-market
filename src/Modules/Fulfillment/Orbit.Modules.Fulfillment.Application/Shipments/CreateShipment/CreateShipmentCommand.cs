using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Fulfillment.Application.Shipments.CreateShipment;

internal sealed record CreateShipmentCommand(
    Guid SubOrderId,
    Guid ActorUserId,
    bool IsAdmin,
    string? CarrierCode = null,
    string? ManualTrackingNumber = null) : ICommand<CreateShipmentResponse>;

internal sealed record CreateShipmentResponse(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    string LabelUrl,
    bool IsManualFallback,
    DateTimeOffset CreatedAt);

internal sealed class CreateShipmentCommandValidator : AbstractValidator<CreateShipmentCommand>
{
    public CreateShipmentCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.CarrierCode).MaximumLength(TrackingNumber.MaxCarrierCodeLength);
        RuleFor(x => x.ManualTrackingNumber).MaximumLength(TrackingNumber.MaxValueLength);
    }
}

internal sealed class CreateShipmentCommandHandler(
    IPendingShipmentRepository pendingShipmentRepository,
    IShipmentRepository shipmentRepository,
    IFulfillmentStoreAccessGateway storeAccessGateway,
    IOrderingApi orderingApi,
    ICourierGatewayFactory courierGatewayFactory,
    TimeProvider timeProvider,
    ILogger<CreateShipmentCommandHandler> logger)
    : ICommandHandler<CreateShipmentCommand, CreateShipmentResponse>
{
    private static readonly Error PendingShipmentNotFound =
        Error.NotFound("Fulfillment.PendingShipmentNotFound", "Pending shipment snapshot was not found for this sub-order.");

    private static readonly Error UnauthorizedStoreAction =
        Error.Forbidden("Fulfillment.UnauthorizedStoreAction", "You do not have permission to book shipments for this store.");

    private static readonly Error SubOrderNotPacked =
        Error.Conflict("Fulfillment.SubOrderNotPacked", "Sub-order must be in Packed status before booking a shipment.");

    public async Task<Result<CreateShipmentResponse>> HandleAsync(
        CreateShipmentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.shipment.create");
        activity?.SetTag("orbit.fulfillment.sub_order_id", request.SubOrderId);

        PendingShipment? pending = await pendingShipmentRepository
            .GetBySubOrderIdAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (pending is null)
        {
            return RecordFailure("create_shipment", "not_found", PendingShipmentNotFound);
        }

        activity?.SetTag("orbit.fulfillment.store_id", pending.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await storeAccessGateway
                .IsStoreMemberAsync(pending.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return RecordFailure("create_shipment", "store_gateway_error", membership.Error);
            }

            if (!membership.Value)
            {
                FulfillmentApplicationTelemetry.StoreAccessDenied(logger, "CreateShipment", pending.StoreId, request.ActorUserId);
                return RecordFailure("create_shipment", "forbidden", UnauthorizedStoreAction);
            }
        }

        if (pending.BookedShipmentId is not null
            || await shipmentRepository.GetBySubOrderIdAsync(request.SubOrderId, ShipmentDirection.Outbound, cancellationToken).ConfigureAwait(false) is not null)
        {
            return RecordFailure("create_shipment", "already_booked", ShipmentErrors.PendingShipmentAlreadyBooked);
        }

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null || !string.Equals(subOrder.Status, "Packed", StringComparison.OrdinalIgnoreCase))
        {
            return RecordFailure("create_shipment", "not_packed", SubOrderNotPacked);
        }

        ShippingAddress addr = pending.ShippingAddress;
        CourierBookingRequest bookingRequest = new(
            pending.SubOrderId,
            pending.StoreId,
            request.CarrierCode,
            new CourierAddress(
                addr.RecipientName,
                addr.Phone,
                addr.Line1,
                addr.Line2,
                addr.City,
                addr.GovernorateCode,
                addr.PostalCode,
                addr.CountryCode),
            IdempotencyKey: $"shipment:{pending.SubOrderId:D}",
            ManualTrackingNumber: request.ManualTrackingNumber);

        Result<CourierBookingResult> booking = await courierGatewayFactory
            .CreateShipmentAsync(bookingRequest, cancellationToken)
            .ConfigureAwait(false);
        if (booking.IsFailure)
        {
            return RecordFailure("create_shipment", "courier_failed", booking.Error);
        }

        Result<TrackingNumber> trackingResult = TrackingNumber.Create(booking.Value.CarrierCode, booking.Value.TrackingNumber);
        if (trackingResult.IsFailure)
        {
            return RecordFailure("create_shipment", "invalid_tracking", trackingResult.Error);
        }

        Result<Shipment> shipmentResult = Shipment.CreateOutbound(
            pending.SubOrderId,
            pending.StoreId,
            trackingResult.Value,
            timeProvider);
        if (shipmentResult.IsFailure)
        {
            return RecordFailure("create_shipment", "domain_failed", shipmentResult.Error);
        }

        Shipment shipment = shipmentResult.Value;
        Result markBooked = pending.MarkBooked(shipment.Id, timeProvider);
        if (markBooked.IsFailure)
        {
            return RecordFailure("create_shipment", "mark_booked_failed", markBooked.Error);
        }

        await shipmentRepository.AddAsync(shipment, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.fulfillment.shipment_id", shipment.Id.Value);
        activity?.SetTag("orbit.fulfillment.carrier", shipment.TrackingNumber.CarrierCode);
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "create_shipment"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        FulfillmentApplicationTelemetry.ShipmentCreated(
            logger,
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.TrackingNumber.CarrierCode,
            booking.Value.IsManualFallback);

        return Result.Success(new CreateShipmentResponse(
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.Status.ToString(),
            shipment.TrackingNumber.CarrierCode,
            shipment.TrackingNumber.Value,
            booking.Value.LabelUrl,
            booking.Value.IsManualFallback,
            shipment.CreatedAt));
    }

    private static Result<CreateShipmentResponse> RecordFailure(string operation, string outcome, Error error)
    {
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
        return Result.Failure<CreateShipmentResponse>(error);
    }
}
