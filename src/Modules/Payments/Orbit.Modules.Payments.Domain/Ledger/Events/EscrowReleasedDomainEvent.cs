using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record EscrowReleasedDomainEvent(
    JournalEntryId JournalEntryId,
    Guid SubOrderId,
    Guid VendorId,
    Money Amount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
