namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record VendorBalanceCreditedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid JournalEntryId,
    Guid VendorId,
    long AmountMinorUnits,
    string CurrencyCode);
