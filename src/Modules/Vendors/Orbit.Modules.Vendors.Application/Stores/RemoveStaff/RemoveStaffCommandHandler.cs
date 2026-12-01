using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.RemoveStaff;

internal sealed class RemoveStaffCommandHandler(
    IStoreRepository storeRepository,
    TimeProvider timeProvider,
    ILogger<RemoveStaffCommandHandler> logger)
    : ICommandHandler<RemoveStaffCommand>
{
    public async Task<Result> HandleAsync(
        RemoveStaffCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.remove_staff");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.member_id", request.MemberId);
        activity?.SetTag("orbit.vendors.actor_user_id", request.ActorUserId);

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        Result removeResult = store.RemoveMember(
            request.ActorUserId,
            StoreMemberId.From(request.MemberId),
            timeProvider);
        if (removeResult.IsFailure)
        {
            return removeResult.Error;
        }

        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "remove_staff"),
            new KeyValuePair<string, object?>("outcome", "removed"));
        StoreTelemetry.StaffRemoved(logger, store.Id.Value, request.MemberId, request.ActorUserId);

        return Result.Success();
    }
}
