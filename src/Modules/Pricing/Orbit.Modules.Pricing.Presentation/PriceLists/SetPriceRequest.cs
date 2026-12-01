namespace Orbit.Modules.Pricing.Presentation.PriceLists;

public sealed record SetPriceRequest(
    long UnitPriceMinorUnits,
    string CurrencyCode = "EGP",
    DateTimeOffset? EffectiveFrom = null,
    DateTimeOffset? EffectiveTo = null);
