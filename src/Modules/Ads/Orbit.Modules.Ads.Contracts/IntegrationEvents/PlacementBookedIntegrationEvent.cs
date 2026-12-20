namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record PlacementBookedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid BookingId,
    Guid SlotId,
    Guid StoreId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long TotalFeeMinorUnits,
    string CurrencyCode);
