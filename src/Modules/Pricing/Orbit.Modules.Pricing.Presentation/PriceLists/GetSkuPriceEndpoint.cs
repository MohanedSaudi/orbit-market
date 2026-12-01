using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Presentation.PriceLists;

internal static class GetSkuPriceEndpoint
{
    public static RouteHandlerBuilder MapGetSkuPrice(this RouteGroupBuilder group) =>
        group.MapGet("/skus/{skuId:guid}", HandleAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("GetSkuPrice")
            .Produces<SkuPriceDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid skuId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<SkuPriceDto?> result = await dispatcher
            .SendAsync(new GetSkuPriceQuery(skuId), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        return result.Value is null
            ? Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                Error.NotFound("Pricing.SkuNotFound", "No active price entry was found for the requested SKU."),
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path))
            : Results.Ok(result.Value);
    }
}
