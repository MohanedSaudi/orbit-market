using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.StockItems.AdjustStock;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Presentation.StockItems;

internal static class AdjustStockEndpoint
{
    public static RouteHandlerBuilder MapAdjustStock(this RouteGroupBuilder group) =>
        group.MapPost("/stock-items/{stockItemId:guid}/adjustments", HandleAsync)
            .RequireAuthorization(InventoryPolicies.Authenticated)
            .WithName("AdjustStock")
            .Produces<StockItemDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid stockItemId,
        AdjustStockRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!InventoryClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return InventoryClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<StockItemDto> result = await dispatcher
            .SendAsync(
                new AdjustStockCommand(
                    stockItemId,
                    actorUserId,
                    InventoryClaimsHelper.IsAdmin(user),
                    request.Delta,
                    request.Reason,
                    request.Reference),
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
