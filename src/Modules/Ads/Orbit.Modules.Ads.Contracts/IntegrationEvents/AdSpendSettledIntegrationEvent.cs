namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record AdSpendSettledIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SettlementBatchId,
    Guid CampaignId,
    Guid StoreId,
    int ClickCount,
    long TotalAmountMinorUnits,
    string CurrencyCode,
    DateTimeOffset PeriodStartsAt,
    DateTimeOffset PeriodEndsAt);
