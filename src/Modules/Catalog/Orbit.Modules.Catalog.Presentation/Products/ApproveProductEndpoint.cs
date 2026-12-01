using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.ApproveProduct;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class ApproveProductEndpoint
{
    public static RouteHandlerBuilder MapApproveProduct(this RouteGroupBuilder group) =>
        group.MapPost("/products/{productId:guid}/approve", HandleAsync)
            .RequireAuthorization(CatalogPolicies.Moderator)
            .WithName("ApproveProduct")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid productId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid reviewerUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result result = await dispatcher
            .SendAsync(new ApproveProductCommand(productId, reviewerUserId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
