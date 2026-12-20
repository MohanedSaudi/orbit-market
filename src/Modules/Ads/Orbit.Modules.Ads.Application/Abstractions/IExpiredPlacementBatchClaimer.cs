using Orbit.Modules.Ads.Domain.Placements;

namespace Orbit.Modules.Ads.Application.Abstractions;

internal interface IExpiredPlacementBatchClaimer
{
    Task<IReadOnlyList<PlacementBooking>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}
