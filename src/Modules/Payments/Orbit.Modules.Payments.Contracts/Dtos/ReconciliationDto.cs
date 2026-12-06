namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record ReconciliationDiscrepancyDto(
    Guid DiscrepancyId,
    string Type,
    string ProviderTransactionId,
    Guid? PaymentIntentId,
    string OperationType,
    long ExpectedLedgerMinorUnits,
    long ProviderReportedMinorUnits,
    long DifferenceMinorUnits,
    string CurrencyCode,
    string Description);

public sealed record ReconciliationRunDto(
    Guid ReconciliationRunId,
    DateOnly ReportDate,
    string ProviderName,
    string CurrencyCode,
    string Status,
    int LedgerItemCount,
    int ProviderItemCount,
    long LedgerNetMinorUnits,
    long ProviderNetMinorUnits,
    DateTimeOffset ExecutedAt,
    IReadOnlyList<ReconciliationDiscrepancyDto> Discrepancies);
