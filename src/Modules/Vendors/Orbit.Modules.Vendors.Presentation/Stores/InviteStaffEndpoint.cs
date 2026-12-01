using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Stores.InviteStaff;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Presentation.Stores;

internal static class InviteStaffEndpoint
{
    public static RouteHandlerBuilder MapInviteStaff(this RouteGroupBuilder group) =>
        group.MapPost("/stores/{storeId:guid}/staff/invitations", HandleAsync)
            .RequireAuthorization(VendorsPolicies.StoreOwner)
            .WithName("InviteStoreStaff")
            .Produces<InviteStaffResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        InviteStaffRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<Guid> result = await dispatcher
            .SendAsync(
                new InviteStaffCommand(storeId, actorUserId, request.Email, request.InvitedUserId, request.Role),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: memberId => Results.Created(
                $"/api/v1/vendors/stores/{storeId:D}/staff/{memberId:D}",
                new InviteStaffResponse(memberId)),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
