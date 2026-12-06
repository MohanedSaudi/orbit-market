using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Reconciliation;

namespace Orbit.Modules.Payments.Application.Reconciliation;

internal sealed record ProviderSettlementLine(
    string ProviderTransactionId,
    string OperationType,
    long AmountMinorUnits,
    string CurrencyCode,
    DateTimeOffset SettledAt);

internal interface IProviderSettlementReportClient
{
    string ProviderName { get; }

    Task<Result<IReadOnlyList<ProviderSettlementLine>>> FetchDailySettlementReportAsync(
        DateOnly reportDate,
        string currencyCode,
        CancellationToken cancellationToken);
}

internal interface IReconciliationLedgerReader
{
    Task<IReadOnlyList<LedgerSettlementItem>> GetDailyCashMovementsAsync(
        DateOnly reportDate,
        string providerName,
        Currency currency,
        CancellationToken cancellationToken);
}

internal interface IReconciliationReadRepository
{
    Task<ReconciliationRunDto?> GetByDateAsync(
        DateOnly reportDate,
        string providerName,
        string currencyCode,
        CancellationToken cancellationToken);
}

internal static class ReconciliationMapper
{
    public static ReconciliationRunDto ToDto(ReconciliationRun run) =>
        new(
            run.Id.Value,
            run.ReportDate,
            run.ProviderName,
            run.Currency.Code,
            run.Status.ToString(),
            run.LedgerItemCount,
            run.ProviderItemCount,
            run.LedgerNetMinorUnits,
            run.ProviderNetMinorUnits,
            run.ExecutedAt,
            [.. run.Discrepancies.Select(d => new ReconciliationDiscrepancyDto(
                d.Id.Value,
                d.Type.ToString(),
                d.ProviderTransactionId,
                d.PaymentIntentId,
                d.OperationType.ToString(),
                d.ExpectedLedgerAmount.MinorUnits,
                d.ProviderReportedAmount.MinorUnits,
                d.DifferenceMinorUnits,
                d.ExpectedLedgerAmount.Currency.Code,
                d.Description))]);
}
