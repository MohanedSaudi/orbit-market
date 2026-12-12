using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Presentation.FlashSales;

internal static class GetFlashSaleEndpoint
{
    public static RouteHandlerBuilder MapGetFlashSale(this RouteGroupBuilder group) =>
        group.MapGet("/flash-sales/{skuId:guid}", HandleAsync)
            .RequireAuthorization(InventoryPolicies.Authenticated)
            .WithName("GetFlashSale")
            .Produces<FlashSaleRuleDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid skuId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<FlashSaleRuleDto> result = await dispatcher
            .SendAsync(new GetFlashSaleQuery(skuId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
