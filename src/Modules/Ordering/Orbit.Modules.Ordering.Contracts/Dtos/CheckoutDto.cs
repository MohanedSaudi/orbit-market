namespace Orbit.Modules.Ordering.Contracts.Dtos;

public sealed record CheckoutStatusDto(
    Guid OrderGroupId,
    Guid BuyerId,
    string Step,
    long GrandTotalMinorUnits,
    string CurrencyCode,
    Guid? PaymentIntentId,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<Guid> SubOrderIds,
    string? FailureReason);
