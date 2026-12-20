using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal sealed record CampaignId : StronglyTypedId
{
    private CampaignId(Guid value)
        : base(value)
    {
    }

    public static CampaignId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CampaignId From(Guid value) => new(value);
}
