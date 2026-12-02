using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal sealed record PaymentIntentId : StronglyTypedId
{
    private PaymentIntentId(Guid value)
        : base(value)
    {
    }

    public static PaymentIntentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PaymentIntentId From(Guid value) => new(value);
}
