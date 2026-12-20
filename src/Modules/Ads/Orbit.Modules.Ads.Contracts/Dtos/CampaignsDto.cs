namespace Orbit.Modules.Ads.Contracts.Dtos;

public sealed record CampaignDto(
    Guid CampaignId,
    Guid StoreId,
    string Name,
    string Status,
    long MaxCpcMinorUnits,
    long DailyBudgetLimitMinorUnits,
    long DailyBudgetSpentMinorUnits,
    string CurrencyCode,
    DateOnly BudgetDate,
    DateTimeOffset? ScheduleStartsAt,
    DateTimeOffset? ScheduleEndsAt);
