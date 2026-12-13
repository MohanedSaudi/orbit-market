using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Fulfillment.Application.Shipments.CreateReturnShipment;

internal sealed record CreateReturnShipmentCommand(
    Guid SubOrderId,
    Guid ActorUserId,
    bool IsAdmin,
    string? CarrierCode = null,
    string? ManualTrackingNumber = null) : ICommand<CreateReturnShipmentResponse>;

internal sealed record CreateReturnShipmentResponse(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    string LabelUrl,
    bool IsManualFallback,
    DateTimeOffset CreatedAt);

internal sealed class CreateReturnShipmentCommandValidator : AbstractValidator<CreateReturnShipmentCommand>
{
    public CreateReturnShipmentCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.CarrierCode).MaximumLength(TrackingNumber.MaxCarrierCodeLength);
        RuleFor(x => x.ManualTrackingNumber).MaximumLength(TrackingNumber.MaxValueLength);
    }
}

internal sealed class CreateReturnShipmentCommandHandler(
    IPendingShipmentRepository pendingShipmentRepository,
    IShipmentRepository shipmentRepository,
    IFulfillmentStoreAccessGateway storeAccessGateway,
    IOrderingApi orderingApi,
    ICourierGatewayFactory courierGatewayFactory,
    TimeProvider timeProvider,
    ILogger<CreateReturnShipmentCommandHandler> logger)
    : ICommandHandler<CreateReturnShipmentCommand, CreateReturnShipmentResponse>
{
    private static readonly Error SubOrderContextNotFound =
        Error.NotFound("Fulfillment.ReturnContextNotFound", "Shipment context was not found for this sub-order.");

    private static readonly Error UnauthorizedStoreAction =
        Error.Forbidden("Fulfillment.UnauthorizedStoreAction", "You do not have permission to create return shipments for this store.");

    private static readonly Error ReturnShipmentAlreadyCreated =
        Error.Conflict("Fulfillment.ReturnShipmentAlreadyCreated", "A return shipment already exists for this sub-order.");

    public async Task<Result<CreateReturnShipmentResponse>> HandleAsync(
        CreateReturnShipmentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.return_shipment.create");
        activity?.SetTag("orbit.fulfillment.sub_order_id", request.SubOrderId);

        (Guid StoreId, CourierAddress PickupAddress)? context = await ResolveContextAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (context is null)
        {
            return RecordFailure("create_return_shipment", "not_found", SubOrderContextNotFound);
        }

        Guid storeId = context.Value.StoreId;
        activity?.SetTag("orbit.fulfillment.store_id", storeId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await storeAccessGateway
                .IsStoreMemberAsync(storeId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return RecordFailure("create_return_shipment", "store_gateway_error", membership.Error);
            }

            if (!membership.Value)
            {
                FulfillmentApplicationTelemetry.StoreAccessDenied(logger, "CreateReturnShipment", storeId, request.ActorUserId);
                return RecordFailure("create_return_shipment", "forbidden", UnauthorizedStoreAction);
            }
        }

        Shipment? existing = await shipmentRepository
            .GetBySubOrderIdAsync(request.SubOrderId, ShipmentDirection.Return, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return RecordFailure("create_return_shipment", "already_exists", ReturnShipmentAlreadyCreated);
        }

        CourierBookingRequest bookingRequest = new(
            request.SubOrderId,
            storeId,
            request.CarrierCode,
            context.Value.PickupAddress,
            IdempotencyKey: $"return-shipment:{request.SubOrderId:D}",
            ManualTrackingNumber: request.ManualTrackingNumber,
            IsReturn: true);

        Result<CourierBookingResult> booking = await courierGatewayFactory
            .CreateShipmentAsync(bookingRequest, cancellationToken)
            .ConfigureAwait(false);
        if (booking.IsFailure)
        {
            return RecordFailure("create_return_shipment", "courier_failed", booking.Error);
        }

        Result<TrackingNumber> trackingResult = TrackingNumber.Create(booking.Value.CarrierCode, booking.Value.TrackingNumber);
        if (trackingResult.IsFailure)
        {
            return RecordFailure("create_return_shipment", "invalid_tracking", trackingResult.Error);
        }

        Result<Shipment> shipmentResult = Shipment.CreateReturn(
            request.SubOrderId,
            storeId,
            trackingResult.Value,
            timeProvider);
        if (shipmentResult.IsFailure)
        {
            return RecordFailure("create_return_shipment", "domain_failed", shipmentResult.Error);
        }

        Shipment shipment = shipmentResult.Value;
        await shipmentRepository.AddAsync(shipment, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.fulfillment.shipment_id", shipment.Id.Value);
        activity?.SetTag("orbit.fulfillment.carrier", shipment.TrackingNumber.CarrierCode);
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "create_return_shipment"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        FulfillmentApplicationTelemetry.ReturnShipmentCreated(
            logger,
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.TrackingNumber.CarrierCode,
            booking.Value.IsManualFallback);

        return Result.Success(new CreateReturnShipmentResponse(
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

    private async Task<(Guid StoreId, CourierAddress PickupAddress)?> ResolveContextAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        PendingShipment? pending = await pendingShipmentRepository
            .GetBySubOrderIdAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (pending is not null)
        {
            ShippingAddress addr = pending.ShippingAddress;
            return (pending.StoreId, new CourierAddress(
                addr.RecipientName,
                addr.Phone,
                addr.Line1,
                addr.Line2,
                addr.City,
                addr.GovernorateCode,
                addr.PostalCode,
                addr.CountryCode));
        }

        SubOrderSummaryDto? summary = await orderingApi
            .GetSubOrderSummaryAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (summary is null)
        {
            return null;
        }

        OrderAddressDto dto = summary.ShippingAddress;
        return (summary.StoreId, new CourierAddress(
            dto.RecipientName,
            dto.Phone,
            dto.Line1,
            dto.Line2,
            dto.City,
            dto.GovernorateCode,
            dto.PostalCode,
            dto.CountryCode));
    }

    private static Result<CreateReturnShipmentResponse> RecordFailure(string operation, string outcome, Error error)
    {
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
        return Result.Failure<CreateReturnShipmentResponse>(error);
    }
}
