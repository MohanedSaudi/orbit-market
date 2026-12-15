namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PayoutBatchApprovedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PayoutBatchId,
    string IdempotencyKey,
    Guid ReviewedBy,
    Guid ApprovedBy,
    long TotalAmountMinorUnits,
    string CurrencyCode,
    int LineCount);
