using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;

namespace Orbit.Modules.Catalog.Presentation.Categories;

internal static class GetCategoryTreeEndpoint
{
    public static RouteHandlerBuilder MapGetCategoryTree(this RouteGroupBuilder group) =>
        group.MapGet("/categories/tree", HandleAsync)
            .RequireAuthorization(CatalogPolicies.PublicRead)
            .WithName("GetCategoryTree")
            .Produces<GetCategoryTreeResponse>(StatusCodes.Status200OK);

    private static async Task<IResult> HandleAsync(
        IDispatcher dispatcher,
        HttpContext httpContext,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        Result<GetCategoryTreeResponse> result = await dispatcher
            .SendAsync(new GetCategoryTreeQuery(includeInactive), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
