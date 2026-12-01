using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.UnpublishProduct;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class UnpublishProductEndpoint
{
    public static RouteHandlerBuilder MapUnpublishProduct(this RouteGroupBuilder group) =>
        group.MapPost("/products/{productId:guid}/unpublish", HandleAsync)
            .RequireAuthorization(CatalogPolicies.Authenticated)
            .WithName("UnpublishProduct")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid productId,
        UnpublishProductRequest request,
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
        Result result = await dispatcher
            .SendAsync(
                new UnpublishProductCommand(productId, actorUserId, isModeratorOrAdmin, request.Reason),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
