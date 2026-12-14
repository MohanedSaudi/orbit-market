using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

internal sealed record CategoryCommissionRateId : StronglyTypedId
{
    private CategoryCommissionRateId(Guid value)
        : base(value)
    {
    }

    public static CategoryCommissionRateId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CategoryCommissionRateId From(Guid value) => new(value);
}
