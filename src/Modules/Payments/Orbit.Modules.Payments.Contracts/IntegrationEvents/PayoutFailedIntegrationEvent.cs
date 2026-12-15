namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PayoutFailedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PayoutBatchId,
    Guid PayoutLineId,
    Guid VendorId,
    Guid BankAccountId,
    long AmountMinorUnits,
    string CurrencyCode,
    string FailureReason);
