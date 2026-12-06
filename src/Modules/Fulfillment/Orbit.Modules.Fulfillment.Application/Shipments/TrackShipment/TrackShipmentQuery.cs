using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;

namespace Orbit.Modules.Fulfillment.Application.Shipments.TrackShipment;

internal sealed record TrackShipmentQuery(
    Guid ShipmentId,
    Guid ActorUserId,
    bool IsAdmin) : IQuery<TrackShipmentResponse>;

internal sealed record TrackShipmentEventItem(
    string ExternalEventId,
    string ReportedStatus,
    string? Location,
    string? Description,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt);

internal sealed record TrackShipmentResponse(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Direction,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? FailedAt,
    IReadOnlyList<TrackShipmentEventItem> Events);

internal sealed class TrackShipmentQueryValidator : AbstractValidator<TrackShipmentQuery>
{
    public TrackShipmentQueryValidator()
    {
        RuleFor(x => x.ShipmentId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class TrackShipmentQueryHandler(
    IShipmentReadRepository readRepository,
    IFulfillmentStoreAccessGateway storeAccessGateway,
    ILogger<TrackShipmentQueryHandler> logger)
    : IQueryHandler<TrackShipmentQuery, TrackShipmentResponse>
{
    private static readonly Error ShipmentNotFound =
        Error.NotFound("Fulfillment.ShipmentNotFound", "Shipment was not found.");

    private static readonly Error ShipmentAccessDenied =
        Error.Forbidden("Fulfillment.ShipmentAccessDenied", "You do not have permission to track this shipment.");

    public async Task<Result<TrackShipmentResponse>> HandleAsync(
        TrackShipmentQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.shipment.track");
        activity?.SetTag("orbit.fulfillment.shipment_id", request.ShipmentId);

        ShipmentTrackingRecord? record = await readRepository
            .GetTrackingAsync(request.ShipmentId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return Result.Failure<TrackShipmentResponse>(ShipmentNotFound);
        }

        if (!request.IsAdmin && record.BuyerId != request.ActorUserId)
        {
            Result<bool> membership = await storeAccessGateway
                .IsStoreMemberAsync(record.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<TrackShipmentResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                FulfillmentApplicationTelemetry.StoreAccessDenied(logger, "TrackShipment", record.StoreId, request.ActorUserId);
                return Result.Failure<TrackShipmentResponse>(ShipmentAccessDenied);
            }
        }

        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "track_shipment"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));

        return Result.Success(new TrackShipmentResponse(
            record.ShipmentId,
            record.SubOrderId,
            record.StoreId,
            record.Direction,
            record.Status,
            record.CarrierCode,
            record.TrackingNumber,
            record.CreatedAt,
            record.UpdatedAt,
            record.DeliveredAt,
            record.FailedAt,
            [.. record.Events.Select(static e => new TrackShipmentEventItem(
                e.ExternalEventId,
                e.ReportedStatus,
                e.Location,
                e.Description,
                e.OccurredAt,
                e.RecordedAt))]));
    }
}
