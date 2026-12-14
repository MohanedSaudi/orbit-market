using Orbit.BuildingBlocks.Application.Authorization;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;
using Orbit.Modules.Vendors.Application.Stores.InviteStaff;
using Orbit.Modules.Vendors.Application.Stores.RemoveStaff;
using Orbit.Modules.Vendors.Application.Stores.UpdateStoreProfile;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores;

/// <summary>
/// Enforces store-scoped membership for store owner commands inside the dispatcher pipeline.
/// </summary>
internal sealed class StoreMembershipAuthorizer(
    IStoreReadRepository storeReadRepository)
    : IRequestAuthorizer<UpdateStoreProfileCommand>,
      IRequestAuthorizer<InviteStaffCommand>,
      IRequestAuthorizer<RemoveStaffCommand>,
      IRequestAuthorizer<SubscribeProPlanCommand>
{
    public Task<Result> AuthorizeAsync(UpdateStoreProfileCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken);
    }

    public Task<Result> AuthorizeAsync(InviteStaffCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken);
    }

    public Task<Result> AuthorizeAsync(RemoveStaffCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken);
    }

    public Task<Result> AuthorizeAsync(SubscribeProPlanCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken);
    }

    private async Task<Result> AuthorizeStoreMemberAsync(Guid storeId, Guid actorUserId, CancellationToken cancellationToken)
    {
        // Let FluentValidation produce 400 Bad Request for empty identifiers rather than 403 Forbidden.
        if (storeId == Guid.Empty || actorUserId == Guid.Empty)
        {
            return Result.Success();
        }

        bool isMember = await storeReadRepository
            .IsStoreMemberAsync(storeId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return isMember ? Result.Success() : StoreErrors.UnauthorizedStoreAction;
    }
}
