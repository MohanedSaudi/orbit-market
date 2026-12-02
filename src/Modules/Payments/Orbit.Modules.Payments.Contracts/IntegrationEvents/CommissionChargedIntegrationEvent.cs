namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record CommissionChargedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid JournalEntryId,
    Guid SubOrderId,
    Guid VendorId,
    long CommissionMinorUnits,
    string CurrencyCode);
