namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record PlacementExpiredIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid BookingId,
    Guid SlotId,
    Guid StoreId);
