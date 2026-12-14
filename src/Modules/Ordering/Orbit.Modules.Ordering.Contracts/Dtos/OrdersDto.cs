namespace Orbit.Modules.Ordering.Contracts.Dtos;

public sealed record OrderAddressDto(
    string RecipientName,
    string Phone,
    string Line1,
    string? Line2,
    string City,
    string GovernorateCode,
    string? PostalCode,
    string CountryCode);

public sealed record OrderLinePriceSnapshotDto(
    long UnitPriceMinorUnits,
    long GrossAmountMinorUnits,
    long DiscountAmountMinorUnits,
    long NetAmountMinorUnits,
    decimal TaxRate,
    long TaxAmountMinorUnits,
    decimal CommissionRate,
    string CurrencyCode,
    DateTimeOffset PricedAt,
    long MinItemCommissionFeeMinorUnits = 0);

public sealed record OrderLineDto(
    Guid OrderLineId,
    Guid SkuId,
    string SkuCode,
    int Quantity,
    bool IsCancelled,
    OrderLinePriceSnapshotDto PriceSnapshot);

public sealed record SubOrderSummaryDto(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string Status,
    long SubtotalMinorUnits,
    long ShippingFeeMinorUnits,
    long TotalMinorUnits,
    string CurrencyCode,
    OrderAddressDto ShippingAddress,
    DateTimeOffset PlacedAt,
    DateTimeOffset? ReturnWindowClosesAt,
    IReadOnlyList<OrderLineDto> Lines);
