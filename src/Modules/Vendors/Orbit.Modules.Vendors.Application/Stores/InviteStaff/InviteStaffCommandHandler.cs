using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.InviteStaff;

internal sealed class InviteStaffCommandHandler(
    IStoreRepository storeRepository,
    TimeProvider timeProvider,
    ILogger<InviteStaffCommandHandler> logger)
    : ICommandHandler<InviteStaffCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        InviteStaffCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.invite_staff");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.actor_user_id", request.ActorUserId);

        if (!Enum.TryParse(request.Role, ignoreCase: true, out StoreMemberRole role) ||
            int.TryParse(request.Role, out _))
        {
            return StoreUseCaseErrors.InvalidMemberRole;
        }

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        Result<StoreMember> inviteResult = store.InviteStaff(
            request.ActorUserId,
            request.Email,
            request.InvitedUserId,
            role,
            timeProvider);
        if (inviteResult.IsFailure)
        {
            return inviteResult.Error;
        }

        Guid memberId = inviteResult.Value.Id.Value;
        activity?.SetTag("orbit.vendors.member_id", memberId);
        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "invite_staff"),
            new KeyValuePair<string, object?>("outcome", "invited"));
        StoreTelemetry.StaffInvited(logger, store.Id.Value, memberId, role, request.ActorUserId);

        return Result.Success(memberId);
    }
}
