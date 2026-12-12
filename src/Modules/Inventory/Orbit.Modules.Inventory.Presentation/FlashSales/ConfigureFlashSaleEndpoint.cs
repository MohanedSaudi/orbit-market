using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Presentation.FlashSales;

internal static class ConfigureFlashSaleEndpoint
{
    private const int DefaultBucketCount = 16;

    public static RouteHandlerBuilder MapConfigureFlashSale(this RouteGroupBuilder group) =>
        group.MapPost("/flash-sales", HandleAsync)
            .RequireAuthorization(InventoryPolicies.Authenticated)
            .WithName("ConfigureFlashSale")
            .Produces<FlashSaleRuleDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        ConfigureFlashSaleRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!InventoryClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return InventoryClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        int bucketCount = request.BucketCount ?? DefaultBucketCount;

        Result<FlashSaleRuleDto> result = await dispatcher
            .SendAsync(
                new ConfigureFlashSaleCommand(
                    request.StockItemId,
                    actorUserId,
                    InventoryClaimsHelper.IsAdmin(user),
                    request.MaxPerBuyer,
                    request.TotalAllocated,
                    bucketCount,
                    request.StartsAt,
                    request.EndsAt),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Created($"/api/v1/inventory/flash-sales/{result.Value.SkuId:D}", result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
