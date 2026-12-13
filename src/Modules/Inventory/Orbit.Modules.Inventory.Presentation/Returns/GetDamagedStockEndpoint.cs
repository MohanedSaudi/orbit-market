using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Returns.GetDamagedStock;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Presentation.Returns;

internal static class GetDamagedStockEndpoint
{
    public static RouteHandlerBuilder MapGetDamagedStock(this RouteGroupBuilder group) =>
        group.MapGet("/stores/{storeId:guid}/damaged-stock", HandleAsync)
            .RequireAuthorization(InventoryPolicies.StoreMember)
            .WithName("GetDamagedStock")
            .Produces<GetDamagedStockResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!InventoryClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return InventoryClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<GetDamagedStockResponse> result = await dispatcher
            .SendAsync(
                new GetDamagedStockQuery(
                    storeId,
                    actorUserId,
                    InventoryClaimsHelper.IsAdmin(user),
                    limit ?? 50),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
