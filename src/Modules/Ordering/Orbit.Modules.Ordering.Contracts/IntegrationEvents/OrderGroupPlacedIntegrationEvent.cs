namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderGroupAppliedPromotionItem(
    Guid PromotionId,
    Guid StoreId,
    long DiscountAmountMinorUnits,
    string CurrencyCode);

public sealed record OrderGroupPlacedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid? PaymentIntentId,
    string? CouponCode,
    long GrandTotalMinorUnits,
    string CurrencyCode,
    IReadOnlyList<Guid> ReservationIds,
    IReadOnlyList<Guid> SubOrderIds,
    Guid? AppliedCouponId = null,
    long AppliedCouponDiscountMinorUnits = 0,
    IReadOnlyList<OrderGroupAppliedPromotionItem>? AppliedPromotions = null);
