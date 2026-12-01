using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.AcceptInvitation;

internal sealed class AcceptInvitationCommandHandler(
    IStoreRepository storeRepository,
    IIdentityApi identityApi,
    TimeProvider timeProvider,
    ILogger<AcceptInvitationCommandHandler> logger)
    : ICommandHandler<AcceptInvitationCommand>
{
    public async Task<Result> HandleAsync(
        AcceptInvitationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.accept_invitation");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.member_id", request.MemberId);
        activity?.SetTag("orbit.vendors.user_id", request.UserId);

        Store? store = await storeRepository
            .GetByIdAsync(StoreId.From(request.StoreId), cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        UserProfileDto? profile = await identityApi
            .GetUserProfileAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return StoreUseCaseErrors.UserProfileNotFound;
        }

        if (string.IsNullOrWhiteSpace(profile.Email))
        {
            return StoreUseCaseErrors.UserEmailUnavailable;
        }

        Result acceptResult = store.AcceptInvitation(
            StoreMemberId.From(request.MemberId),
            request.UserId,
            profile.Email,
            timeProvider);
        if (acceptResult.IsFailure)
        {
            return acceptResult.Error;
        }

        StoreTelemetry.StoreActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "accept_invitation"),
            new KeyValuePair<string, object?>("outcome", "accepted"));
        StoreTelemetry.InvitationAccepted(logger, store.Id.Value, request.MemberId, request.UserId);

        return Result.Success();
    }
}
