using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal sealed record JournalEntryId : StronglyTypedId
{
    private JournalEntryId(Guid value)
        : base(value)
    {
    }

    public static JournalEntryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static JournalEntryId From(Guid value) => new(value);
}
