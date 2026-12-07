namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public sealed record CouponExhaustedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CouponId,
    Guid StoreId,
    string CouponCode,
    int GlobalCap,
    int UsedCount);
