using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements;

internal sealed record PlacementSlotId : StronglyTypedId
{
    private PlacementSlotId(Guid value)
        : base(value)
    {
    }

    public static PlacementSlotId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PlacementSlotId From(Guid value) => new(value);
}

internal sealed record PlacementBookingId : StronglyTypedId
{
    private PlacementBookingId(Guid value)
        : base(value)
    {
    }

    public static PlacementBookingId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PlacementBookingId From(Guid value) => new(value);
}
