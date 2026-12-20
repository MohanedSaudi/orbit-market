namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record AdClickChargedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ClickId,
    Guid AuctionId,
    Guid CampaignId,
    Guid StoreId,
    Guid ProductId,
    int SlotPosition,
    long ChargedAmountMinorUnits,
    string CurrencyCode);
