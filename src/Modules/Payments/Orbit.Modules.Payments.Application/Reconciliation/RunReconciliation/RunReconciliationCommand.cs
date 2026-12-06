using System.Diagnostics;
using System.Globalization;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Reconciliation;

namespace Orbit.Modules.Payments.Application.Reconciliation.RunReconciliation;

internal sealed record RunReconciliationCommand(
    DateOnly? ReportDate = null,
    string CurrencyCode = "EGP") : ICommand<ReconciliationRunDto>;

internal sealed class RunReconciliationCommandValidator : AbstractValidator<RunReconciliationCommand>
{
    public RunReconciliationCommandValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class RunReconciliationCommandHandler(
    IProviderSettlementReportClient providerReportClient,
    IReconciliationLedgerReader ledgerReader,
    IReconciliationRunRepository reconciliationRunRepository,
    TimeProvider timeProvider,
    ILogger<RunReconciliationCommandHandler> logger)
    : ICommandHandler<RunReconciliationCommand, ReconciliationRunDto>
{
    public async Task<Result<ReconciliationRunDto>> HandleAsync(
        RunReconciliationCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.reconciliation.run");

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Currency currency = currencyResult.Value;
        DateOnly todayUtc = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        DateOnly reportDate = request.ReportDate ?? todayUtc.AddDays(-1);
        if (reportDate > todayUtc)
        {
            return ReconciliationErrors.FutureReportDate;
        }

        string providerName = providerReportClient.ProviderName.Trim().ToLowerInvariant();
        activity?.SetTag("payments.reconciliation.report_date", reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        activity?.SetTag("payments.reconciliation.provider", providerName);
        activity?.SetTag("payments.currency", currency.Code);

        // Idempotent by (report_date, provider_name, currency_code): never duplicate runs or discrepancy alerts.
        ReconciliationRun? existing = await reconciliationRunRepository
            .GetByDateAsync(reportDate, providerName, currency, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            activity?.SetTag("payments.reconciliation.idempotent_hit", true);
            return Result.Success(ReconciliationMapper.ToDto(existing));
        }

        Result<IReadOnlyList<ProviderSettlementLine>> providerLinesResult = await providerReportClient
            .FetchDailySettlementReportAsync(reportDate, currency.Code, cancellationToken)
            .ConfigureAwait(false);
        if (providerLinesResult.IsFailure)
        {
            activity?.SetStatus(ActivityStatusCode.Error, providerLinesResult.Error.Code);
            return providerLinesResult.Error;
        }

        Result<IReadOnlyList<ProviderSettlementItem>> mappedProvider = MapProviderLines(providerLinesResult.Value, currency);
        if (mappedProvider.IsFailure)
        {
            return mappedProvider.Error;
        }

        IReadOnlyList<LedgerSettlementItem> ledgerItems = await ledgerReader
            .GetDailyCashMovementsAsync(reportDate, providerName, currency, cancellationToken)
            .ConfigureAwait(false);

        Result<ReconciliationRun> runResult = ReconciliationRun.Reconcile(
            reportDate,
            providerName,
            currency,
            ledgerItems,
            mappedProvider.Value,
            timeProvider);
        if (runResult.IsFailure)
        {
            return runResult.Error;
        }

        ReconciliationRun run = runResult.Value;
        await reconciliationRunRepository.AddAsync(run, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("payments.reconciliation.run_id", run.Id.Value);
        activity?.SetTag("payments.reconciliation.status", run.Status.ToString());
        activity?.SetTag("payments.reconciliation.discrepancy_count", run.Discrepancies.Count);

        PaymentsApplicationTelemetry.ReconciliationRuns.Add(
            1,
            new KeyValuePair<string, object?>("provider", run.ProviderName),
            new KeyValuePair<string, object?>("currency", run.Currency.Code),
            new KeyValuePair<string, object?>("status", run.Status.ToString()));

        if (run.Discrepancies.Count > 0)
        {
            PaymentsApplicationTelemetry.ReconciliationDiscrepancies.Add(
                run.Discrepancies.Count,
                new KeyValuePair<string, object?>("provider", run.ProviderName),
                new KeyValuePair<string, object?>("currency", run.Currency.Code));

            PaymentsApplicationTelemetry.ReconciliationDiscrepanciesDetected(
                logger,
                run.Id.Value,
                run.ReportDate,
                run.ProviderName,
                run.Currency.Code,
                run.Discrepancies.Count,
                run.LedgerNetMinorUnits,
                run.ProviderNetMinorUnits);
        }

        PaymentsApplicationTelemetry.ReconciliationCompleted(
            logger,
            run.Id.Value,
            run.ReportDate,
            run.ProviderName,
            run.Currency.Code,
            run.Status,
            run.LedgerItemCount,
            run.ProviderItemCount,
            run.Discrepancies.Count);

        return Result.Success(ReconciliationMapper.ToDto(run));
    }

    private static Result<IReadOnlyList<ProviderSettlementItem>> MapProviderLines(
        IReadOnlyList<ProviderSettlementLine> lines,
        Currency expectedCurrency)
    {
        List<ProviderSettlementItem> items = new(lines.Count);
        foreach (ProviderSettlementLine line in lines)
        {
            if (!Enum.TryParse(line.OperationType, ignoreCase: true, out SettlementOperationType opType))
            {
                return ReconciliationErrors.InvalidOperationType;
            }

            Result<Currency> lineCurrency = Currency.FromCode(line.CurrencyCode);
            if (lineCurrency.IsFailure)
            {
                return lineCurrency.Error;
            }

            if (lineCurrency.Value != expectedCurrency)
            {
                return ReconciliationErrors.CurrencyMismatch;
            }

            Result<Money> amount = Money.FromMinorUnits(line.AmountMinorUnits, lineCurrency.Value);
            if (amount.IsFailure || amount.Value.MinorUnits <= 0)
            {
                return ReconciliationErrors.InvalidAmount;
            }

            items.Add(new ProviderSettlementItem(line.ProviderTransactionId, opType, amount.Value));
        }

        return Result.Success<IReadOnlyList<ProviderSettlementItem>>(items);
    }
}
