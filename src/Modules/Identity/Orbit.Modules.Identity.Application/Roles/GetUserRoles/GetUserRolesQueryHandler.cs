using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;

namespace Orbit.Modules.Identity.Application.Roles.GetUserRoles;

internal sealed class GetUserRolesQueryHandler(
    IRoleAssignmentReadRepository readRepository) : IQueryHandler<GetUserRolesQuery, GetUserRolesResponse>
{
    public async Task<Result<GetUserRolesResponse>> HandleAsync(
        GetUserRolesQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.get_user_roles");
        activity?.SetTag("orbit.identity.user_id", request.UserId);

        GetUserRolesResponse? response = await readRepository
            .GetByUserIdAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);

        if (response is null)
        {
            return RoleApplicationErrors.UserNotFound;
        }

        return Result.Success(response);
    }
}
