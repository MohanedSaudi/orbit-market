using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Reconciliation.RunReconciliation;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Infrastructure.Jobs;

public sealed class ReconciliationOptions
{
    public const string SectionName = "Payments:Reconciliation";

    public const string DefaultCronExpression = "0 2 * * *";

    public string CronExpression { get; init; } = DefaultCronExpression;

    public IReadOnlyList<string> Currencies { get; init; } = [Currency.Egp.Code];

    public int LookbackDays { get; init; } = 1;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }

        if (Currencies is null || Currencies.Count == 0 || Currencies.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one reconciliation currency must be configured.", nameof(Currencies));
        }

        if (LookbackDays is < 1 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(LookbackDays), "LookbackDays must be between 1 and 30.");
        }
    }
}

public sealed record ReconciliationJobResult(
    DateOnly ReportDate,
    int RunsExecuted,
    int TotalDiscrepanciesFound);

/// <summary>
/// Hangfire-schedulable daily job that reconciles yesterday's provider settlement report against exact
/// Payments ledger cash movements and stages <c>ReconciliationDiscrepancyFound</c> via the transactional outbox
/// whenever a mismatch is detected (US-PAY-03). Per AR-04, never exposed over HTTP.
/// </summary>
public sealed class ReconciliationJob
{
    public const string JobId = "payments-daily-reconciliation";

    public const string DefaultCronExpression = ReconciliationOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ReconciliationOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReconciliationJob> _logger;

    public ReconciliationJob(
        IServiceScopeFactory scopeFactory,
        IOptions<ReconciliationOptions> options,
        TimeProvider timeProvider,
        ILogger<ReconciliationJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        ReconciliationOptions value = options.Value;
        value.Validate();

        _scopeFactory = scopeFactory;
        _options = value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ReconciliationJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        DateOnly reportDate = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime).AddDays(-_options.LookbackDays);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.jobs.reconciliation");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("payments.reconciliation.report_date", reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        int runsExecuted = 0;
        int totalDiscrepancies = 0;

        foreach (string currency in _options.Currencies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<ReconciliationRunDto> result = await dispatcher
                .SendAsync(new RunReconciliationCommand(reportDate, currency), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"RunReconciliation for {reportDate:yyyy-MM-dd} ({currency}) failed with {result.Error.Code}: {result.Error.Description}");
            }

            runsExecuted++;
            totalDiscrepancies += result.Value.Discrepancies.Count;
        }

        activity?.SetTag("payments.reconciliation.runs_executed", runsExecuted);
        activity?.SetTag("payments.reconciliation.total_discrepancies", totalDiscrepancies);
        PaymentsApplicationTelemetry.ReconciliationJobCompleted(_logger, reportDate, runsExecuted, totalDiscrepancies);

        return new ReconciliationJobResult(reportDate, runsExecuted, totalDiscrepancies);
    }
}
