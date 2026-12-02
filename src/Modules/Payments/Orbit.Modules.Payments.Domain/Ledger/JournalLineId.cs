using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal sealed record JournalLineId : StronglyTypedId
{
    private JournalLineId(Guid value)
        : base(value)
    {
    }

    public static JournalLineId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static JournalLineId From(Guid value) => new(value);
}
