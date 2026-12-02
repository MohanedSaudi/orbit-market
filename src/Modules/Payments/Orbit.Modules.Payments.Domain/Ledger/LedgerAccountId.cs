using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal sealed record LedgerAccountId : StronglyTypedId
{
    private LedgerAccountId(Guid value)
        : base(value)
    {
    }

    public static LedgerAccountId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static LedgerAccountId From(Guid value) => new(value);
}
