using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Infrastructure.Jobs;

public sealed class QualityScoreRefreshOptions
{
    public const string DefaultCronExpression = "0 * * * *";
    public const int MaxBatchSize = 1000;

    public int BatchSize { get; init; } = 200;
    public int MaxBatchesPerRun { get; init; } = 50;
    public string CronExpression { get; init; } = DefaultCronExpression;

    public decimal RelevanceWeight { get; init; } = 0.40m;
    public decimal RatingWeight { get; init; } = 0.20m;
    public decimal ConversionRateWeight { get; init; } = 0.25m;
    public decimal StockAvailabilityWeight { get; init; } = 0.15m;

    public void Validate()
    {
        if (BatchSize is < 1 or > MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(BatchSize), $"BatchSize must be between 1 and {MaxBatchSize}.");
        }

        if (MaxBatchesPerRun is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBatchesPerRun), "MaxBatchesPerRun must be between 1 and 1000.");
        }

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }

        Result<QualityScoreWeights> weights = BuildWeights();
        if (weights.IsFailure)
        {
            throw new ArgumentOutOfRangeException(nameof(RelevanceWeight), weights.Error.Description);
        }
    }

    internal Result<QualityScoreWeights> BuildWeights() =>
        QualityScoreWeights.Create(RelevanceWeight, RatingWeight, ConversionRateWeight, StockAvailabilityWeight);
}

public sealed record QualityScoreRefreshJobResult(int TotalRefreshed, int TotalSkipped, int BatchesExecuted);

/// <summary>
/// Hangfire-schedulable recurring job that recomputes campaign quality scores in bounded keyset batches.
/// </summary>
public sealed partial class QualityScoreRefreshJob
{
    public const string JobId = "ads-refresh-quality-scores";
    public const string DefaultCronExpression = QualityScoreRefreshOptions.DefaultCronExpression;

    private static readonly Meter Meter = new(AdsTelemetry.MeterName);
    private static readonly Counter<long> QualityScoresRefreshed = Meter.CreateCounter<long>(
        "orbit.ads.quality_scores.refreshed",
        unit: "{score}",
        description: "Campaign quality scores refreshed by background job.");

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly QualityScoreRefreshOptions _options;
    private readonly QualityScoreWeights _weights;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<QualityScoreRefreshJob> _logger;

    public QualityScoreRefreshJob(
        IServiceScopeFactory scopeFactory,
        QualityScoreRefreshOptions options,
        TimeProvider timeProvider,
        ILogger<QualityScoreRefreshJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _weights = options.BuildWeights().Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<QualityScoreRefreshJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.jobs.quality_score_refresh");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.ads.batch_size", _options.BatchSize);

        int totalRefreshed = 0;
        int totalSkipped = 0;
        int batchesExecuted = 0;
        CampaignId? cursor = null;

        for (int batchIndex = 0; batchIndex < _options.MaxBatchesPerRun; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IQualityScoreSignalProvider provider = scope.ServiceProvider.GetRequiredService<IQualityScoreSignalProvider>();
            IQualityScoreStore store = scope.ServiceProvider.GetRequiredService<IQualityScoreStore>();

            IReadOnlyList<CampaignQualityInput> inputs = await provider
                .GetBatchAsync(cursor, _options.BatchSize, cancellationToken)
                .ConfigureAwait(false);

            if (inputs.Count == 0)
            {
                break;
            }

            DateTimeOffset refreshedAt = _timeProvider.GetUtcNow();
            List<CampaignQualityScore> batchScores = new(inputs.Count);

            foreach (CampaignQualityInput input in inputs)
            {
                Result<QualityScoreSignals> signals = QualityScoreSignals.Create(
                    input.Relevance,
                    input.Rating,
                    input.ConversionRate,
                    input.StockAvailability);

                if (signals.IsFailure)
                {
                    totalSkipped++;
                    LogInvalidQualitySignals(_logger, input.CampaignId.Value, input.ProductId);
                    continue;
                }

                QualityScore score = QualityScore.Compute(signals.Value, _weights).Value;
                batchScores.Add(new CampaignQualityScore(input.CampaignId, input.ProductId, score, refreshedAt));
            }

            if (batchScores.Count > 0)
            {
                await store.SaveBatchAsync(batchScores, cancellationToken).ConfigureAwait(false);
                totalRefreshed += batchScores.Count;
                QualityScoresRefreshed.Add(batchScores.Count);
            }

            batchesExecuted++;
            cursor = inputs[^1].CampaignId;

            if (inputs.Count < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.ads.total_refreshed", totalRefreshed);
        activity?.SetTag("orbit.ads.total_skipped", totalSkipped);
        activity?.SetTag("orbit.ads.batches_executed", batchesExecuted);
        LogRefreshCompleted(_logger, totalRefreshed, totalSkipped, batchesExecuted);

        return new QualityScoreRefreshJobResult(totalRefreshed, totalSkipped, batchesExecuted);
    }

    [LoggerMessage(
        EventId = 11001,
        Level = LogLevel.Warning,
        Message = "Skipped invalid quality score signals for campaign {CampaignId}, product {ProductId}")]
    private static partial void LogInvalidQualitySignals(ILogger logger, Guid campaignId, Guid productId);

    [LoggerMessage(
        EventId = 11002,
        Level = LogLevel.Information,
        Message = "QualityScoreRefreshJob completed: refreshed={TotalRefreshed}, skipped={TotalSkipped}, batches={BatchesExecuted}")]
    private static partial void LogRefreshCompleted(ILogger logger, int totalRefreshed, int totalSkipped, int batchesExecuted);
}
