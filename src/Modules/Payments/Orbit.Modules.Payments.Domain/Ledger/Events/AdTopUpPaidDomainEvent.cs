using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger.Events;

internal sealed record AdTopUpPaidDomainEvent(
    JournalEntryId JournalEntryId,
    Guid TopUpId,
    Guid StoreId,
    Money Amount,
    Guid PaymentIntentId,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
