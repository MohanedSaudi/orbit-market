using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal sealed record PromotionBudget
{
    private PromotionBudget()
    {
        Currency = Currency.Egp;
    }

    private PromotionBudget(long? totalBudgetMinorUnits, long spentBudgetMinorUnits, Currency currency)
    {
        TotalBudgetMinorUnits = totalBudgetMinorUnits;
        SpentBudgetMinorUnits = spentBudgetMinorUnits;
        Currency = currency;
    }

    public long? TotalBudgetMinorUnits { get; private set; }

    public long SpentBudgetMinorUnits { get; private set; }

    public Currency Currency { get; private set; }

    public Money? TotalBudget => TotalBudgetMinorUnits.HasValue
        ? Money.FromMinorUnits(TotalBudgetMinorUnits.Value, Currency).Value
        : null;

    public Money SpentAmount => Money.FromMinorUnits(SpentBudgetMinorUnits, Currency).Value;

    public Money? RemainingBudget => TotalBudgetMinorUnits.HasValue
        ? Money.FromMinorUnits(Math.Max(0, TotalBudgetMinorUnits.Value - SpentBudgetMinorUnits), Currency).Value
        : null;

    public bool IsExhausted => TotalBudgetMinorUnits.HasValue && SpentBudgetMinorUnits >= TotalBudgetMinorUnits.Value;

    public static Result<PromotionBudget> Create(Money? totalBudget, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        if (totalBudget is not null)
        {
            if (totalBudget.Currency != currency)
            {
                return PromotionErrors.BudgetCurrencyMismatch;
            }

            if (totalBudget.IsZero)
            {
                return PromotionErrors.InvalidBudget;
            }
        }

        return Result.Success(new PromotionBudget(totalBudget?.MinorUnits, spentBudgetMinorUnits: 0, currency));
    }
}
