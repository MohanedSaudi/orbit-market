using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Placements;

namespace Orbit.Modules.Ads.Application.Placements.ExpirePlacements;

internal sealed class ExpirePlacementsCommandHandler(
    IExpiredPlacementBatchClaimer batchClaimer,
    TimeProvider timeProvider)
    : ICommandHandler<ExpirePlacementsCommand, ExpirePlacementsResult>
{
    public async Task<Result<ExpirePlacementsResult>> HandleAsync(
        ExpirePlacementsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.placements.expire_batch");
        activity?.SetTag("orbit.ads.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<PlacementBooking> claimed = await batchClaimer
            .ClaimExpiredBatchAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int expiredCount = 0;
        foreach (PlacementBooking booking in claimed)
        {
            Result expireResult = booking.Expire(timeProvider);
            if (expireResult.IsSuccess)
            {
                expiredCount++;
            }
        }

        if (expiredCount > 0)
        {
            AdsTelemetry.PlacementsExpired.Add(expiredCount);
        }

        activity?.SetTag("orbit.ads.expired_count", expiredCount);
        return Result.Success(new ExpirePlacementsResult(expiredCount));
    }
}
