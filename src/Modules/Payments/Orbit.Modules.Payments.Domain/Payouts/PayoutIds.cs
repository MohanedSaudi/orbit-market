using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts;

internal sealed record PayoutBatchId : StronglyTypedId
{
    private PayoutBatchId(Guid value)
        : base(value)
    {
    }

    public static PayoutBatchId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PayoutBatchId From(Guid value) => new(value);
}

internal sealed record PayoutLineId : StronglyTypedId
{
    private PayoutLineId(Guid value)
        : base(value)
    {
    }

    public static PayoutLineId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PayoutLineId From(Guid value) => new(value);
}
