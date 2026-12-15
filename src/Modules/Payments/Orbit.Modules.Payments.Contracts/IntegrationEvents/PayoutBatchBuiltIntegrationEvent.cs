namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PayoutBatchBuiltIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PayoutBatchId,
    string IdempotencyKey,
    long TotalAmountMinorUnits,
    string CurrencyCode,
    int LineCount,
    int SkippedCount);
