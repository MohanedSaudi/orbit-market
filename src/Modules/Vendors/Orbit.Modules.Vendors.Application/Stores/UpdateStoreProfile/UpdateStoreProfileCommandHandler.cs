using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.UpdateStoreProfile;

internal sealed class UpdateStoreProfileCommandHandler(
    IStoreRepository storeRepository,
    TimeProvider timeProvider,
    ILogger<UpdateStoreProfileCommandHandler> logger)
    : ICommandHandler<UpdateStoreProfileCommand>
{
    public async Task<Result> HandleAsync(
        UpdateStoreProfileCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.update_store_profile");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.actor_user_id", request.ActorUserId);

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        Result<StoreSettings> settingsResult = StoreSettings.Create(
            request.ReturnPolicy,
            request.ShippingPolicy,
            request.SupportEmail,
            request.SupportPhone);
        if (settingsResult.IsFailure)
        {
            return settingsResult.Error;
        }

        Result updateResult = store.UpdateProfile(
            request.ActorUserId,
            request.Name,
            request.NameAr,
            settingsResult.Value,
            timeProvider);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "update_profile"),
            new KeyValuePair<string, object?>("outcome", "updated"));
        StoreTelemetry.ProfileUpdated(logger, store.Id.Value, request.ActorUserId);

        return Result.Success();
    }
}
