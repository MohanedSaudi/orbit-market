namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record EscrowReleasedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid JournalEntryId,
    Guid SubOrderId,
    Guid VendorId,
    long AmountMinorUnits,
    string CurrencyCode);
