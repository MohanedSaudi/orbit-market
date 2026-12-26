using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Tiers.GetVendorTierPlan;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Presentation.Plans;

internal static class GetVendorTierPlanEndpoint
{
    public static RouteHandlerBuilder MapGetVendorTierPlan(this RouteGroupBuilder group) =>
        group.MapGet("/stores/{storeId:guid}/tier-plan", HandleAsync)
            .RequireAuthorization(VendorsPolicies.StoreMember)
            .WithName("GetVendorTierPlan")
            .Produces<VendorTierPlanDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid userId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<VendorTierPlanDto> result = await dispatcher
            .SendAsync(new GetVendorTierPlanQuery(storeId, userId, VendorClaimsHelper.IsAdmin(user)), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: dto => Results.Ok(dto),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
