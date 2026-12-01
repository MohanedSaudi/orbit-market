using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products;
using Orbit.Modules.Catalog.Application.Products.SubmitProduct;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class SubmitProductEndpoint
{
    public static RouteHandlerBuilder MapSubmitProduct(this RouteGroupBuilder group) =>
        group.MapPost("/products/{productId:guid}/submit", HandleAsync)
            .RequireAuthorization(CatalogPolicies.Authenticated)
            .WithName("SubmitProduct")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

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

        Result result = await dispatcher
            .SendAsync(new SubmitProductCommand(productId, actorUserId), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsSuccess)
        {
            return Results.NoContent();
        }

        int validationStatusCode = string.Equals(
            result.Error.Code,
            ProductUseCaseErrors.SubmissionValidationFailedCode,
            StringComparison.Ordinal)
            ? StatusCodes.Status422UnprocessableEntity
            : StatusCodes.Status400BadRequest;

        return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            result.Error,
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path,
            validationStatusCode: validationStatusCode));
    }
}
