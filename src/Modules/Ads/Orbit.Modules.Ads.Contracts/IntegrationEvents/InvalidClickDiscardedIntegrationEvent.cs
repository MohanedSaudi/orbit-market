namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record InvalidClickDiscardedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ClickId,
    Guid AuctionId,
    Guid CampaignId,
    Guid StoreId,
    Guid ProductId,
    string Reason);
