using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record LedgerReversalPostedDomainEvent(
    JournalEntryId ReversalEntryId,
    JournalEntryId ReversedEntryId,
    Money Amount,
    string Reason,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
