using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.GetProduct;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class GetProductEndpoint
{
    public static RouteHandlerBuilder MapGetProduct(this RouteGroupBuilder group) =>
        group.MapGet("/products/{productId:guid}", HandleAsync)
            .RequireAuthorization(CatalogPolicies.Authenticated)
            .WithName("GetProduct")
            .Produces<GetProductResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid productId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        bool isModeratorOrAdmin = CatalogClaimsHelper.IsModeratorOrAdmin(user);
        Result<GetProductResponse> result = await dispatcher
            .SendAsync(new GetProductQuery(productId, actorUserId, isModeratorOrAdmin), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
