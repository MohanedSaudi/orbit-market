using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal sealed record DailyBudget
{
    private DailyBudget(long limitMinorUnits, long spentTodayMinorUnits, Currency currency, DateOnly budgetDate)
    {
        LimitMinorUnits = limitMinorUnits;
        SpentTodayMinorUnits = spentTodayMinorUnits;
        Currency = currency;
        BudgetDate = budgetDate;
    }

    private DailyBudget()
    {
        Currency = null!;
    }

    public long LimitMinorUnits { get; private init; }

    public long SpentTodayMinorUnits { get; private init; }

    public Currency Currency { get; private init; }

    public DateOnly BudgetDate { get; private init; }

    public Money Limit => Money.FromMinorUnits(LimitMinorUnits, Currency).Value;

    public Money SpentToday => Money.FromMinorUnits(SpentTodayMinorUnits, Currency).Value;

    public Money Remaining => Money.FromMinorUnits(Math.Max(0, LimitMinorUnits - SpentTodayMinorUnits), Currency).Value;

    public bool IsExhausted => SpentTodayMinorUnits >= LimitMinorUnits;

    public static Result<DailyBudget> Create(Money limit, DateOnly budgetDate)
    {
        ArgumentNullException.ThrowIfNull(limit);

        if (limit.MinorUnits <= 0)
        {
            return CampaignErrors.NonPositiveDailyBudget;
        }

        return Result.Success(new DailyBudget(limit.MinorUnits, 0, limit.Currency, budgetDate));
    }

    public Result<DailyBudget> TrySpend(Money amount)
    {
        ArgumentNullException.ThrowIfNull(amount);

        if (amount.Currency != Currency)
        {
            return CampaignErrors.CurrencyMismatch;
        }

        if (amount.MinorUnits <= 0)
        {
            return CampaignErrors.InvalidSpendAmount;
        }

        if (SpentTodayMinorUnits > LimitMinorUnits - amount.MinorUnits)
        {
            return CampaignErrors.DailyBudgetExceeded;
        }

        return Result.Success(new DailyBudget(
            LimitMinorUnits,
            SpentTodayMinorUnits + amount.MinorUnits,
            Currency,
            BudgetDate));
    }

    public Result<DailyBudget> UpdateLimit(Money newLimit)
    {
        ArgumentNullException.ThrowIfNull(newLimit);

        if (newLimit.Currency != Currency)
        {
            return CampaignErrors.CurrencyMismatch;
        }

        if (newLimit.MinorUnits <= 0)
        {
            return CampaignErrors.NonPositiveDailyBudget;
        }

        return Result.Success(new DailyBudget(
            newLimit.MinorUnits,
            SpentTodayMinorUnits,
            Currency,
            BudgetDate));
    }

    public DailyBudget ResetForDate(DateOnly newDate) =>
        new(LimitMinorUnits, 0, Currency, newDate);
}
