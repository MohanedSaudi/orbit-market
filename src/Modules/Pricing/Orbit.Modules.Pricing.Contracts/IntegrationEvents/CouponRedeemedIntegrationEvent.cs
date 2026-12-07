namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public sealed record CouponRedeemedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid RedemptionId,
    Guid CouponId,
    Guid StoreId,
    string CouponCode,
    Guid BuyerId,
    Guid OrderGroupId,
    long DiscountAmountMinorUnits,
    string CurrencyCode);
