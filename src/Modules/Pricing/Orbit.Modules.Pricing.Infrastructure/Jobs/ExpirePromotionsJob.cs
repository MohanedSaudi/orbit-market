using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Promotions.ExpirePromotions;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Infrastructure.Jobs;

public sealed class ExpirePromotionsOptions
{
    public const string DefaultCronExpression = "*/5 * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > ExpirePromotionsCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {ExpirePromotionsCommandValidator.MaxBatchSize}.");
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

public sealed record ExpirePromotionsJobResult(
    int TotalExpired,
    int BatchesExecuted);

/// <summary>
/// Hangfire-schedulable recurring job that expires active promotions whose end date has passed
/// and stages <c>PromotionExpired</c> integration events through the transactional outbox.
/// </summary>
public sealed class ExpirePromotionsJob
{
    public const string JobId = "pricing-expire-promotions";

    public const string DefaultCronExpression = ExpirePromotionsOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExpirePromotionsOptions _options;
    private readonly ILogger<ExpirePromotionsJob> _logger;

    public ExpirePromotionsJob(
        IServiceScopeFactory scopeFactory,
        ExpirePromotionsOptions options,
        ILogger<ExpirePromotionsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<ExpirePromotionsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.jobs.expire_promotions");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.pricing.batch_size", _options.BatchSize);

        int totalExpired = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<ExpirePromotionsResultDto> result = await dispatcher
                .SendAsync(new ExpirePromotionsCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"ExpirePromotions batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalExpired += result.Value.ExpiredCount;

            if (result.Value.ExpiredCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.pricing.total_expired", totalExpired);
        activity?.SetTag("orbit.pricing.batches_executed", batchesExecuted);
        PricingTelemetry.PromotionsExpiredBatch(_logger, totalExpired);

        return new ExpirePromotionsJobResult(totalExpired, batchesExecuted);
    }
}
