using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Domain.Shipments.Events;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed class Shipment : AggregateRoot<ShipmentId>
{
    private readonly List<ShipmentTrackingEvent> _trackingEvents = [];

    private Shipment()
    {
        TrackingNumber = null!;
    }

    private Shipment(
        ShipmentId id,
        Guid subOrderId,
        Guid storeId,
        ShipmentDirection direction,
        ShipmentStatus status,
        TrackingNumber trackingNumber,
        DateTimeOffset createdAt)
        : base(id)
    {
        SubOrderId = subOrderId;
        StoreId = storeId;
        Direction = direction;
        Status = status;
        TrackingNumber = trackingNumber;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid SubOrderId { get; private set; }

    public Guid StoreId { get; private set; }

    public ShipmentDirection Direction { get; private set; }

    public ShipmentStatus Status { get; private set; }

    public TrackingNumber TrackingNumber { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public DateTimeOffset? FailedAt { get; private set; }

    public DateTimeOffset? ReturnReceivedAt { get; private set; }

    public IReadOnlyList<ShipmentTrackingEvent> TrackingEvents => _trackingEvents.AsReadOnly();

    public static Result<Shipment> CreateOutbound(
        Guid subOrderId,
        Guid storeId,
        TrackingNumber trackingNumber,
        TimeProvider timeProvider) =>
        Create(subOrderId, storeId, ShipmentDirection.Outbound, trackingNumber, timeProvider);

    public static Result<Shipment> CreateReturn(
        Guid subOrderId,
        Guid storeId,
        TrackingNumber trackingNumber,
        TimeProvider timeProvider) =>
        Create(subOrderId, storeId, ShipmentDirection.Return, trackingNumber, timeProvider);

    public Result<TrackingUpdateOutcome> MarkInTransit(
        string externalEventId,
        string? location,
        string? description,
        DateTimeOffset occurredAt,
        TimeProvider timeProvider) =>
        RecordTrackingUpdate(
            externalEventId,
            Direction == ShipmentDirection.Return ? ShipmentStatus.ReturnInTransit : ShipmentStatus.InTransit,
            location,
            description,
            occurredAt,
            timeProvider);

    public Result<TrackingUpdateOutcome> MarkDelivered(
        string externalEventId,
        string? location,
        string? description,
        DateTimeOffset occurredAt,
        TimeProvider timeProvider) =>
        RecordTrackingUpdate(externalEventId, ShipmentStatus.Delivered, location, description, occurredAt, timeProvider);

    public Result<TrackingUpdateOutcome> MarkDeliveryFailed(
        string externalEventId,
        string? location,
        string? reason,
        DateTimeOffset occurredAt,
        TimeProvider timeProvider) =>
        RecordTrackingUpdate(externalEventId, ShipmentStatus.DeliveryFailed, location, reason, occurredAt, timeProvider);

    public Result<TrackingUpdateOutcome> MarkReturnReceived(
        string externalEventId,
        string? location,
        string? description,
        DateTimeOffset occurredAt,
        TimeProvider timeProvider) =>
        RecordTrackingUpdate(externalEventId, ShipmentStatus.ReturnReceived, location, description, occurredAt, timeProvider);

    public Result<TrackingUpdateOutcome> RecordTrackingUpdate(
        string externalEventId,
        ShipmentStatus reportedStatus,
        string? location,
        string? description,
        DateTimeOffset occurredAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedEventId = string.IsNullOrWhiteSpace(externalEventId)
            ? string.Empty
            : externalEventId.Trim();
        if (normalizedEventId.Length == 0 || normalizedEventId.Length > ShipmentTrackingEvent.MaxExternalEventIdLength)
        {
            return ShipmentErrors.InvalidTrackingEventId;
        }

        if (!MatchesDirection(Direction, reportedStatus))
        {
            return ShipmentErrors.StatusDirectionMismatch;
        }

        if (_trackingEvents.Any(e => string.Equals(e.ExternalEventId, normalizedEventId, StringComparison.Ordinal)))
        {
            return Result.Success(TrackingUpdateOutcome.Duplicate);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string? normalizedLocation = NormalizeOptional(location, ShipmentTrackingEvent.MaxLocationLength);
        string? normalizedDescription = NormalizeOptional(description, ShipmentTrackingEvent.MaxDescriptionLength);

        _trackingEvents.Add(new ShipmentTrackingEvent(
            StronglyTypedId.NewGuid(timeProvider),
            Id,
            normalizedEventId,
            reportedStatus,
            normalizedLocation,
            normalizedDescription,
            occurredAt,
            now));

        if (!CanAdvance(Status, reportedStatus))
        {
            return Result.Success(TrackingUpdateOutcome.IgnoredOutOfOrder);
        }

        Status = reportedStatus;
        UpdatedAt = now;

        switch (reportedStatus)
        {
            case ShipmentStatus.InTransit:
            case ShipmentStatus.OutForDelivery:
                RaiseDomainEvent(new ShipmentInTransitDomainEvent(Id, SubOrderId, TrackingNumber, normalizedLocation, timeProvider));
                break;

            case ShipmentStatus.Delivered:
                DeliveredAt = occurredAt.ToUniversalTime();
                RaiseDomainEvent(new ShipmentDeliveredDomainEvent(Id, SubOrderId, TrackingNumber, DeliveredAt.Value, timeProvider));
                break;

            case ShipmentStatus.DeliveryFailed:
                FailedAt = occurredAt.ToUniversalTime();
                RaiseDomainEvent(new DeliveryFailedDomainEvent(
                    Id,
                    SubOrderId,
                    TrackingNumber,
                    normalizedDescription ?? "Delivery failed",
                    timeProvider));
                break;

            case ShipmentStatus.ReturnReceived:
                ReturnReceivedAt = occurredAt.ToUniversalTime();
                RaiseDomainEvent(new ReturnReceivedDomainEvent(Id, SubOrderId, StoreId, ReturnReceivedAt.Value, timeProvider));
                break;
        }

        return Result.Success(TrackingUpdateOutcome.Applied);
    }

    private static Result<Shipment> Create(
        Guid subOrderId,
        Guid storeId,
        ShipmentDirection direction,
        TrackingNumber trackingNumber,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(trackingNumber);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (subOrderId == Guid.Empty)
        {
            return ShipmentErrors.InvalidSubOrderId;
        }

        if (storeId == Guid.Empty)
        {
            return ShipmentErrors.InvalidStoreId;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        ShipmentId id = ShipmentId.New(timeProvider);
        ShipmentStatus initialStatus = direction == ShipmentDirection.Return
            ? ShipmentStatus.ReturnCreated
            : ShipmentStatus.Created;

        Shipment shipment = new(id, subOrderId, storeId, direction, initialStatus, trackingNumber, now);

        if (direction == ShipmentDirection.Return)
        {
            shipment.RaiseDomainEvent(new ReturnShipmentCreatedDomainEvent(id, subOrderId, storeId, trackingNumber, timeProvider));
        }
        else
        {
            shipment.RaiseDomainEvent(new ShipmentCreatedDomainEvent(id, subOrderId, storeId, trackingNumber, timeProvider));
        }

        return Result.Success(shipment);
    }

    private static bool MatchesDirection(ShipmentDirection direction, ShipmentStatus status) =>
        direction switch
        {
            ShipmentDirection.Outbound => status is ShipmentStatus.Created
                or ShipmentStatus.InTransit
                or ShipmentStatus.OutForDelivery
                or ShipmentStatus.Delivered
                or ShipmentStatus.DeliveryFailed,
            ShipmentDirection.Return => status is ShipmentStatus.ReturnCreated
                or ShipmentStatus.ReturnInTransit
                or ShipmentStatus.ReturnReceived,
            _ => false,
        };

    private static bool CanAdvance(ShipmentStatus current, ShipmentStatus target) =>
        (current, target) switch
        {
            (ShipmentStatus.Created, ShipmentStatus.InTransit or ShipmentStatus.OutForDelivery or ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed) => true,
            (ShipmentStatus.InTransit, ShipmentStatus.OutForDelivery or ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed) => true,
            (ShipmentStatus.OutForDelivery, ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed) => true,
            (ShipmentStatus.ReturnCreated, ShipmentStatus.ReturnInTransit or ShipmentStatus.ReturnReceived) => true,
            (ShipmentStatus.ReturnInTransit, ShipmentStatus.ReturnReceived) => true,
            _ => false,
        };

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
