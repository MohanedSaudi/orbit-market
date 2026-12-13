using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Application.Shipments.ReceiveReturn;

internal sealed record ReceiveReturnCommand(
    Guid ShipmentId,
    Guid ActorUserId,
    bool IsAdmin,
    string? ScanEventId = null,
    string? WarehouseLocation = null,
    string? Notes = null) : ICommand<ReceiveReturnResponse>;

internal sealed record ReceiveReturnResponse(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Status,
    string Outcome,
    DateTimeOffset? ReturnReceivedAt);

internal sealed class ReceiveReturnCommandValidator : AbstractValidator<ReceiveReturnCommand>
{
    public ReceiveReturnCommandValidator()
    {
        RuleFor(x => x.ShipmentId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.ScanEventId).MaximumLength(ShipmentTrackingEvent.MaxExternalEventIdLength);
        RuleFor(x => x.WarehouseLocation).MaximumLength(ShipmentTrackingEvent.MaxLocationLength);
        RuleFor(x => x.Notes).MaximumLength(ShipmentTrackingEvent.MaxDescriptionLength);
    }
}

internal sealed class ReceiveReturnCommandHandler(
    IShipmentRepository shipmentRepository,
    IFulfillmentStoreAccessGateway storeAccessGateway,
    TimeProvider timeProvider,
    ILogger<ReceiveReturnCommandHandler> logger)
    : ICommandHandler<ReceiveReturnCommand, ReceiveReturnResponse>
{
    private static readonly Error ShipmentNotFound =
        Error.NotFound("Fulfillment.ShipmentNotFound", "Return shipment was not found.");

    private static readonly Error UnauthorizedStoreAction =
        Error.Forbidden("Fulfillment.UnauthorizedStoreAction", "You do not have permission to receive returns for this store.");

    public async Task<Result<ReceiveReturnResponse>> HandleAsync(
        ReceiveReturnCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.return_shipment.receive");
        activity?.SetTag("orbit.fulfillment.shipment_id", request.ShipmentId);

        Shipment? shipment = await shipmentRepository
            .GetByIdAsync(new ShipmentId(request.ShipmentId), cancellationToken)
            .ConfigureAwait(false);
        if (shipment is null)
        {
            return RecordFailure("receive_return", "not_found", ShipmentNotFound);
        }

        activity?.SetTag("orbit.fulfillment.sub_order_id", shipment.SubOrderId);
        activity?.SetTag("orbit.fulfillment.store_id", shipment.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await storeAccessGateway
                .IsStoreMemberAsync(shipment.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return RecordFailure("receive_return", "store_gateway_error", membership.Error);
            }

            if (!membership.Value)
            {
                FulfillmentApplicationTelemetry.StoreAccessDenied(logger, "ReceiveReturn", shipment.StoreId, request.ActorUserId);
                return RecordFailure("receive_return", "forbidden", UnauthorizedStoreAction);
            }
        }

        string externalEventId = string.IsNullOrWhiteSpace(request.ScanEventId)
            ? $"warehouse-scan:{shipment.Id.Value:D}"
            : request.ScanEventId.Trim();

        Result<TrackingUpdateOutcome> result = shipment.MarkReturnReceived(
            externalEventId,
            request.WarehouseLocation,
            request.Notes,
            timeProvider.GetUtcNow(),
            timeProvider);
        if (result.IsFailure)
        {
            return RecordFailure("receive_return", "domain_failed", result.Error);
        }

        string outcome = result.Value switch
        {
            TrackingUpdateOutcome.Duplicate => "duplicate",
            TrackingUpdateOutcome.IgnoredOutOfOrder => "ignored_out_of_order",
            _ => "applied",
        };

        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "receive_return"),
            new KeyValuePair<string, object?>("outcome", outcome));
        FulfillmentApplicationTelemetry.ReturnReceived(
            logger,
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            outcome);

        return Result.Success(new ReceiveReturnResponse(
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.Status.ToString(),
            outcome,
            shipment.ReturnReceivedAt));
    }

    private static Result<ReceiveReturnResponse> RecordFailure(string operation, string outcome, Error error)
    {
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
        return Result.Failure<ReceiveReturnResponse>(error);
    }
}
