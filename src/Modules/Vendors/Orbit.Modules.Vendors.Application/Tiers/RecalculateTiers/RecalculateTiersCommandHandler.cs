using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Application.Tiers.RecalculateTiers;

internal sealed class RecalculateTiersCommandHandler(
    IVendorMetricsRepository metricsRepository,
    IVendorMetricEventStore metricEventStore,
    IVendorsOutbox outbox,
    TimeProvider timeProvider,
    ILogger<RecalculateTiersCommandHandler> logger)
    : ICommandHandler<RecalculateTiersCommand, RecalculateTiersResultDto>
{
    public async Task<Result<RecalculateTiersResultDto>> HandleAsync(
        RecalculateTiersCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.recalculate_tiers");
        activity?.SetTag("orbit.vendors.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset monthStartUtc = new(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        TierPolicy policy = TierPolicy.Default;

        IReadOnlyList<StoreId> storeIds = await metricEventStore
            .GetPendingEvaluationStoreIdsAsync(monthStartUtc, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        if (storeIds.Count == 0)
        {
            return Result.Success(new RecalculateTiersResultDto(0, 0, 0, 0, 0));
        }

        IReadOnlyDictionary<StoreId, RollingMetricCounts> rollingByStore = await metricEventStore
            .GetRollingMetricsAsync(storeIds, now.AddDays(-policy.RollingWindowDays), now, cancellationToken)
            .ConfigureAwait(false);

        int evaluated = 0, upgraded = 0, downgraded = 0, warned = 0, skipped = 0;

        foreach (StoreId storeId in storeIds)
        {
            VendorMetrics? metrics = await metricsRepository
                .GetByStoreIdAsync(storeId, cancellationToken)
                .ConfigureAwait(false);

            if (metrics is null)
            {
                Result<VendorMetrics> created = VendorMetrics.CreateForStore(storeId, timeProvider);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                metrics = created.Value;
                await metricsRepository.AddAsync(metrics, cancellationToken).ConfigureAwait(false);
            }
            else if (metrics.LastEvaluatedAt.HasValue && metrics.LastEvaluatedAt.Value >= monthStartUtc)
            {
                skipped++;
                continue;
            }

            RollingMetricCounts counts = rollingByStore.GetValueOrDefault(storeId, RollingMetricCounts.Empty);
            Result<RollingMetricsSnapshot> snapshotResult = RollingMetricsSnapshot.Create(
                now,
                counts.CompletedOrders,
                counts.CancelledOrders,
                counts.LateShipments,
                counts.FaultyReturns,
                counts.AverageRating,
                policy.RollingWindowDays);
            if (snapshotResult.IsFailure)
            {
                return snapshotResult.Error;
            }

            Result<TierEvaluationOutcome> evaluationResult = metrics.EvaluateTier(snapshotResult.Value, policy, timeProvider);
            if (evaluationResult.IsFailure)
            {
                return evaluationResult.Error;
            }

            evaluated++;
            TierEvaluationOutcome outcome = evaluationResult.Value;
            switch (outcome.Kind)
            {
                case TierTransitionKind.Upgraded:
                    upgraded++;
                    break;
                case TierTransitionKind.Downgraded:
                    downgraded++;
                    break;
                case TierTransitionKind.DowngradeGraceWarning:
                    warned++;
                    if (outcome.WarningIssued && outcome.GraceEndsAt.HasValue)
                    {
                        Guid warningEventId = StronglyTypedId.NewGuid(timeProvider);
                        VendorTierDowngradeWarningIntegrationEvent warningEvent = new(
                            warningEventId,
                            now,
                            storeId.Value,
                            outcome.EffectiveTier.ToString(),
                            outcome.QualifiedTier.ToString(),
                            outcome.GraceEndsAt.Value);
                        await outbox.EnqueueAsync(
                            warningEventId,
                            VendorEventTypes.VendorTierDowngradeWarning,
                            version: 1,
                            now,
                            storeId.Value.ToString("D"),
                            aggregateVersion: now.ToUnixTimeMilliseconds(),
                            warningEvent,
                            cancellationToken).ConfigureAwait(false);
                    }

                    break;
            }

            VendorsTelemetry.TierEvaluations.Add(1, new KeyValuePair<string, object?>("outcome", outcome.Kind.ToString()));
        }

        VendorsLog.TierRecalculationBatchCompleted(logger, evaluated, upgraded, downgraded, warned, skipped);
        return Result.Success(new RecalculateTiersResultDto(evaluated, upgraded, downgraded, warned, skipped));
    }
}
