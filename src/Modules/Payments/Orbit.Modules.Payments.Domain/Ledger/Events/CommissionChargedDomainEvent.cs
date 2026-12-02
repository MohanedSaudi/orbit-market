using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record CommissionChargedDomainEvent(
    JournalEntryId JournalEntryId,
    Guid SubOrderId,
    Guid VendorId,
    Money CommissionAmount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
