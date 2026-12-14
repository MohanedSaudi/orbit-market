using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Application.Commission;

internal sealed class CommissionOptions
{
    public const string SectionName = "Payments:Commission";

    public decimal GlobalFloorRate { get; set; } = CommissionPolicy.DefaultGlobalFloorRate;

    public decimal DefaultCategoryBaseRate { get; set; } = CommissionPolicy.DefaultFallbackBaseRate;

    public long DefaultMinItemFeeMinorUnits { get; set; }

    public string DefaultCurrencyCode { get; set; } = Currency.Egp.Code;

    public Result<CommissionPolicy> ToPolicy()
    {
        Result<Currency> currencyResult = Currency.FromCode(DefaultCurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> minFeeResult = Money.FromMinorUnits(DefaultMinItemFeeMinorUnits, currencyResult.Value);
        if (minFeeResult.IsFailure)
        {
            return minFeeResult.Error;
        }

        return CommissionPolicy.Create(GlobalFloorRate, DefaultCategoryBaseRate, minFeeResult.Value);
    }
}
