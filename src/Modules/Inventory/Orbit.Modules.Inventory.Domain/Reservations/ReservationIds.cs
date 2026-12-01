using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Reservations;

internal sealed record ReservationId : StronglyTypedId
{
    private ReservationId(Guid value)
        : base(value)
    {
    }

    public static ReservationId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ReservationId From(Guid value) => new(value);
}

internal sealed record ReservationLineId : StronglyTypedId
{
    private ReservationLineId(Guid value)
        : base(value)
    {
    }

    public static ReservationLineId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ReservationLineId From(Guid value) => new(value);
}
