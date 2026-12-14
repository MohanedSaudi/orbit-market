using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers.RecalculateTiers;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Infrastructure.Jobs;

public sealed class RecalculateTiersOptions
{
    public const string DefaultCronExpression = "0 2 1 * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > RecalculateTiersCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {RecalculateTiersCommandValidator.MaxBatchSize}.");
        }

        if (MaxBatchesPerRun is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxBatchesPerRun),
                "MaxBatchesPerRun must be between 1 and 1000.");
        }

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }
    }
}

public sealed record RecalculateTiersJobResult(
    int TotalEvaluated,
    int TotalUpgraded,
    int TotalDowngraded,
    int TotalWarned,
    int TotalSkipped,
    int BatchesExecuted);

/// <summary>
/// Idempotent monthly Hangfire job that evaluates active vendors' 90-day rolling metrics,
/// upgrades eligible stores, issues 1-month downgrade grace warnings, and stages tier change events.
/// Per AR-04, never exposed over HTTP.
/// </summary>
public sealed class RecalculateTiersJob
{
    public const string JobId = "vendors-recalculate-tiers";

    public const string DefaultCronExpression = RecalculateTiersOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RecalculateTiersOptions _options;
    private readonly ILogger<RecalculateTiersJob> _logger;

    public RecalculateTiersJob(
        IServiceScopeFactory scopeFactory,
        RecalculateTiersOptions options,
        ILogger<RecalculateTiersJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<RecalculateTiersJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.jobs.recalculate_tiers");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.vendors.batch_size", _options.BatchSize);

        int totalEvaluated = 0, totalUpgraded = 0, totalDowngraded = 0, totalWarned = 0, totalSkipped = 0, batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<RecalculateTiersResultDto> result = await dispatcher
                .SendAsync(new RecalculateTiersCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"RecalculateTiers batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            RecalculateTiersResultDto dto = result.Value;
            totalEvaluated += dto.EvaluatedCount;
            totalUpgraded += dto.UpgradedCount;
            totalDowngraded += dto.DowngradedCount;
            totalWarned += dto.WarnedCount;
            totalSkipped += dto.SkippedCount;

            if (dto.EvaluatedCount + dto.SkippedCount < _options.BatchSize || dto.EvaluatedCount == 0)
            {
                break;
            }
        }

        activity?.SetTag("orbit.vendors.total_evaluated", totalEvaluated);
        activity?.SetTag("orbit.vendors.batches_executed", batchesExecuted);
        VendorsLog.TierRecalculationBatchCompleted(_logger, totalEvaluated, totalUpgraded, totalDowngraded, totalWarned, totalSkipped);

        return new RecalculateTiersJobResult(totalEvaluated, totalUpgraded, totalDowngraded, totalWarned, totalSkipped, batchesExecuted);
    }
}
