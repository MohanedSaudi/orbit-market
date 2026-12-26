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

public sealed record CampaignPerformanceDto(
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
    DateTimeOffset? ScheduleEndsAt,
    long Impressions = 0,
    long Clicks = 0,
    long SpendMinorUnits = 0,
    long Conversions = 0,
    long RevenueMinorUnits = 0);
