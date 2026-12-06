using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts;

internal sealed record BankAccountId : StronglyTypedId
{
    private BankAccountId(Guid value)
        : base(value)
    {
    }

    public static BankAccountId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static BankAccountId From(Guid value) => new(value);
}
