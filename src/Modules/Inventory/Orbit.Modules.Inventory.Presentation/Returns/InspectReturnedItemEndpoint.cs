using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Returns.InspectReturnedItem;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Presentation.Returns;

internal static class InspectReturnedItemEndpoint
{
    public static RouteHandlerBuilder MapInspectReturnedItem(this RouteGroupBuilder group) =>
        group.MapPost("/returns/{subOrderId:guid}/inspect", HandleAsync)
            .RequireAuthorization(InventoryPolicies.Authenticated)
            .WithName("InspectReturnedItem")
            .Produces<InspectionResultDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid subOrderId,
        InspectReturnedItemRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!InventoryClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return InventoryClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<InspectionResultDto> result = await dispatcher
            .SendAsync(
                new InspectReturnedItemCommand(
                    subOrderId,
                    request.StockItemId,
                    request.Quantity,
                    request.Condition,
                    request.Notes,
                    actorUserId,
                    InventoryClaimsHelper.IsAdmin(user)),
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
