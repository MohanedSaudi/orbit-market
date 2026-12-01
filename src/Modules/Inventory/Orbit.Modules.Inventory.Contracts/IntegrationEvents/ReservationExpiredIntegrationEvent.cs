namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ReservationExpiredIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReservationId,
    Guid OrderGroupId);
