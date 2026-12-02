namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record LedgerReversalPostedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReversalEntryId,
    Guid ReversedEntryId,
    long AmountMinorUnits,
    string CurrencyCode,
    string Reason);
