using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed class ShipmentTrackingEvent : Entity<Guid>
{
    public const int MaxExternalEventIdLength = 128;
    public const int MaxLocationLength = 160;
    public const int MaxDescriptionLength = 500;

    private ShipmentTrackingEvent()
    {
        ShipmentId = null!;
        ExternalEventId = string.Empty;
    }

    internal ShipmentTrackingEvent(
        Guid id,
        ShipmentId shipmentId,
        string externalEventId,
        ShipmentStatus reportedStatus,
        string? location,
        string? description,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt)
        : base(id)
    {
        ShipmentId = shipmentId;
        ExternalEventId = externalEventId;
        ReportedStatus = reportedStatus;
        Location = location;
        Description = description;
        OccurredAt = occurredAt.ToUniversalTime();
        RecordedAt = recordedAt.ToUniversalTime();
    }

    public ShipmentId ShipmentId { get; private set; }

    public string ExternalEventId { get; private set; }

    public ShipmentStatus ReportedStatus { get; private set; }

    public string? Location { get; private set; }

    public string? Description { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }
}
