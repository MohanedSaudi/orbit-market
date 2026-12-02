using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record VendorBalanceCreditedDomainEvent(
    JournalEntryId JournalEntryId,
    Guid VendorId,
    Money Amount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
