using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Clicks;

internal sealed record AdClickId : StronglyTypedId
{
    private AdClickId(Guid value)
        : base(value)
    {
    }

    public static AdClickId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static AdClickId From(Guid value) => new(value);
}
