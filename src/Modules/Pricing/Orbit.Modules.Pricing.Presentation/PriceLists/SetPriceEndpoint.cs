using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.PriceLists.SetPrice;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Presentation.PriceLists;

internal static class SetPriceEndpoint
{
    public static RouteHandlerBuilder MapSetPrice(this RouteGroupBuilder group) =>
        group.MapPut("/skus/{skuId:guid}/price", HandleAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("SetPrice")
            .Produces<SkuPriceDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid skuId,
        SetPriceRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<SkuPriceDto> result = await dispatcher
            .SendAsync(
                new SetPriceCommand(
                    skuId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.UnitPriceMinorUnits,
                    request.CurrencyCode,
                    request.EffectiveFrom,
                    request.EffectiveTo),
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
