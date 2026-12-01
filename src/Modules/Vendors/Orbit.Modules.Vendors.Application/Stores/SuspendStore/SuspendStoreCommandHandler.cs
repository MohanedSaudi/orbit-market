using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.SuspendStore;

internal sealed class SuspendStoreCommandHandler(
    IStoreRepository storeRepository,
    IStoreActiveCache storeActiveCache,
    TimeProvider timeProvider,
    ILogger<SuspendStoreCommandHandler> logger)
    : ICommandHandler<SuspendStoreCommand>
{
    public async Task<Result> HandleAsync(
        SuspendStoreCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.suspend_store");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.admin_user_id", request.AdminUserId);

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        Result suspendResult = store.Suspend(request.Reason, timeProvider);
        if (suspendResult.IsFailure)
        {
            return suspendResult.Error;
        }

        storeActiveCache.Invalidate(request.StoreId);

        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "suspend"),
            new KeyValuePair<string, object?>("outcome", "suspended"));
        StoreTelemetry.StoreSuspended(logger, store.Id.Value, request.AdminUserId);

        return Result.Success();
    }
}
