namespace Orbit.Modules.Pricing.Contracts.Dtos;

public sealed record SkuPriceDto(
    Guid PriceEntryId,
    Guid PriceListId,
    Guid StoreId,
    Guid SkuId,
    string SkuCode,
    long UnitPriceMinorUnits,
    string CurrencyCode,
    decimal TaxRate,
    bool IsPriced,
    DateTimeOffset UpdatedAt);
