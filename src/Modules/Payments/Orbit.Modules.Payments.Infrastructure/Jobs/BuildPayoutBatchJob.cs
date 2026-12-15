using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Payouts.BuildPayoutBatch;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Jobs;

public sealed class PayoutBatchJobOptions
{
    public const string SectionName = "Payments:PayoutBatchJob";

    public const string DefaultCronExpression = "0 1 * * *";

    public string CronExpression { get; init; } = DefaultCronExpression;

    public IReadOnlyList<string> Currencies { get; init; } = [Currency.Egp.Code];

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }

        if (Currencies is null || Currencies.Count == 0 || Currencies.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one payout batch currency must be configured.", nameof(Currencies));
        }
    }
}

public sealed record BuildPayoutBatchJobResult(
    DateOnly BatchDate,
    int BatchesCreated,
    int BatchesReused,
    int CurrenciesSkippedNoEligibleVendors);

/// <summary>
/// Hangfire-schedulable nightly job that builds one vendor payout batch per configured currency
/// with a deterministic daily idempotency key (<c>US-PAY-04</c>, <c>02-order-flows.md Fig 8</c>).
/// Per <c>AR-04</c>, never exposed as a public HTTP endpoint.
/// </summary>
public sealed class BuildPayoutBatchJob
{
    public const string JobId = "payments-nightly-payout-batch";

    public const string DefaultCronExpression = PayoutBatchJobOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PayoutBatchJobOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BuildPayoutBatchJob> _logger;

    public BuildPayoutBatchJob(
        IServiceScopeFactory scopeFactory,
        IOptions<PayoutBatchJobOptions> options,
        TimeProvider timeProvider,
        ILogger<BuildPayoutBatchJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        PayoutBatchJobOptions value = options.Value;
        value.Validate();

        _scopeFactory = scopeFactory;
        _options = value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<BuildPayoutBatchJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow().ToUniversalTime();
        DateOnly batchDate = DateOnly.FromDateTime(nowUtc.UtcDateTime);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.jobs.build_payout_batch");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("payments.payout_batch.date", batchDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        int batchesCreated = 0;
        int batchesReused = 0;
        int skippedNoEligible = 0;

        foreach (string currency in _options.Currencies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string normalizedCurrency = currency.Trim().ToUpperInvariant();
            string idempotencyKey = $"payout-batch:{batchDate:yyyy-MM-dd}:{normalizedCurrency}";

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<BuildPayoutBatchResponse> result = await dispatcher
                .SendAsync(new BuildPayoutBatchCommand(normalizedCurrency, idempotencyKey, AsOfUtc: nowUtc), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                if (result.Error == PayoutErrors.NoEligibleVendors)
                {
                    skippedNoEligible++;
                    continue;
                }

                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"BuildPayoutBatch for {batchDate:yyyy-MM-dd} ({normalizedCurrency}) failed with "
                    + $"{result.Error.Code}: {result.Error.Description}");
            }

            if (result.Value.AlreadyExisted)
            {
                batchesReused++;
            }
            else
            {
                batchesCreated++;
            }
        }

        activity?.SetTag("payments.payout_batch.created", batchesCreated);
        activity?.SetTag("payments.payout_batch.reused", batchesReused);
        activity?.SetTag("payments.payout_batch.skipped_empty", skippedNoEligible);

        PaymentsApplicationTelemetry.BuildPayoutBatchJobCompleted(
            _logger,
            batchDate,
            batchesCreated,
            batchesReused,
            skippedNoEligible);

        return new BuildPayoutBatchJobResult(batchDate, batchesCreated, batchesReused, skippedNoEligible);
    }
}
