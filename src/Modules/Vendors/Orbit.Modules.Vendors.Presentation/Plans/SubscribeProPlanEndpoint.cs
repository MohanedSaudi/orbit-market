using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Presentation.Plans;

internal static class SubscribeProPlanEndpoint
{
    public static RouteHandlerBuilder MapSubscribeProPlan(this RouteGroupBuilder group) =>
        group.MapPost("/stores/{storeId:guid}/plan/pro", HandleAsync)
            .RequireAuthorization(VendorsPolicies.StoreOwner)
            .WithName("SubscribeProPlan")
            .Produces<PlanSubscriptionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PlanSubscriptionDto> result = await dispatcher
            .SendAsync(new SubscribeProPlanCommand(storeId, actorUserId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
