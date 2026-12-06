using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Products.SearchListings;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal static class ListingCacheInvalidationHelper
{
    public static Task ScheduleOrInvalidateAsync(
        IListingCacheInvalidator cacheInvalidator,
        IConsumerPostCommitScheduler? postCommitScheduler,
        Guid productId,
        Guid storeId,
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        if (postCommitScheduler is not null)
        {
            postCommitScheduler.Enqueue(ct =>
                cacheInvalidator.InvalidateProductAsync(productId, storeId, categoryId, ct));
            return Task.CompletedTask;
        }

        return cacheInvalidator.InvalidateProductAsync(productId, storeId, categoryId, cancellationToken);
    }
}
