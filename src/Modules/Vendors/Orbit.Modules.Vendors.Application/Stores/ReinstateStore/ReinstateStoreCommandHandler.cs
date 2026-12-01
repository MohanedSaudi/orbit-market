using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.ReinstateStore;

internal sealed class ReinstateStoreCommandHandler(
    IStoreRepository storeRepository,
    IStoreActiveCache storeActiveCache,
    TimeProvider timeProvider,
    ILogger<ReinstateStoreCommandHandler> logger)
    : ICommandHandler<ReinstateStoreCommand>
{
    public async Task<Result> HandleAsync(
        ReinstateStoreCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.reinstate_store");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.admin_user_id", request.AdminUserId);

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        Result reinstateResult = store.Reinstate(timeProvider);
        if (reinstateResult.IsFailure)
        {
            return reinstateResult.Error;
        }

        storeActiveCache.Invalidate(request.StoreId);

        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "reinstate"),
            new KeyValuePair<string, object?>("outcome", "reinstated"));
        StoreTelemetry.StoreReinstated(logger, store.Id.Value, request.AdminUserId);

        return Result.Success();
    }
}
