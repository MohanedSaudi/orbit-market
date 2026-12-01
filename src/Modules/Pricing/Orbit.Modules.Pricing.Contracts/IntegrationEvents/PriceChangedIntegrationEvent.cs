namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public sealed record PriceChangedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PriceListId,
    Guid PriceEntryId,
    Guid StoreId,
    Guid SkuId,
    long? PreviousUnitPriceMinorUnits,
    long NewUnitPriceMinorUnits,
    string CurrencyCode);
