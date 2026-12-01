namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ReservationReleasedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReservationId,
    Guid OrderGroupId,
    string Reason);
