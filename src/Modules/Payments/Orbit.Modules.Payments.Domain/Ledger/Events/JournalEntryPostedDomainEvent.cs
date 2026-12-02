using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record JournalEntryPostedDomainEvent(
    JournalEntryId JournalEntryId,
    string ReferenceType,
    string ReferenceId,
    Money TotalAmount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
