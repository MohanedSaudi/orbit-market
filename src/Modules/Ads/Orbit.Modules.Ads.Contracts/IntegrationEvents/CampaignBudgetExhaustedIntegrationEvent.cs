namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record CampaignBudgetExhaustedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CampaignId,
    Guid StoreId,
    DateOnly BudgetDate,
    long DailyLimitMinorUnits,
    string CurrencyCode);
