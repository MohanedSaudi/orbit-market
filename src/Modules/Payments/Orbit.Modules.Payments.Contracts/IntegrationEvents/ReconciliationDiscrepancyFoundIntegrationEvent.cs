namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record ReconciliationDiscrepancyFoundIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReconciliationRunId,
    DateOnly ReportDate,
    string ProviderName,
    string CurrencyCode,
    int DiscrepancyCount,
    long LedgerNetMinorUnits,
    long ProviderNetMinorUnits,
    long TotalAbsoluteVarianceMinorUnits);
