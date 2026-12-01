namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ReservationCommittedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReservationId,
    Guid OrderGroupId);
