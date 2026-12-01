namespace Orbit.Modules.Pricing.Application.Abstractions;

internal sealed class PricingPolicyOptions
{
    public const string SectionName = "Pricing";

    public decimal DefaultTaxRate { get; init; } = 0.14m;

    public decimal DefaultCommissionRate { get; init; } = 0.10m;

    public long DefaultFlatShippingFeeMinorUnits { get; init; } = 5000;

    public IReadOnlyCollection<Guid> VatExemptCategoryIds { get; init; } = [];

    public decimal ResolveTaxRate(Guid categoryId) =>
        VatExemptCategoryIds.Contains(categoryId) ? 0m : DefaultTaxRate;
}
