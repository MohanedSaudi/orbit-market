namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record CampaignPausedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CampaignId,
    Guid StoreId,
    string Reason);
