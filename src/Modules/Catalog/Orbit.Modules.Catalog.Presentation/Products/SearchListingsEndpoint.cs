using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.SearchListings;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class SearchListingsEndpoint
{
    public static RouteHandlerBuilder MapSearchListings(this RouteGroupBuilder group) =>
        group.MapGet("/listings", HandleAsync)
            .RequireAuthorization(CatalogPolicies.PublicRead)
            .WithName("SearchListings")
            .Produces<SearchListingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

    private static async Task<IResult> HandleAsync(
        IDispatcher dispatcher,
        HttpContext httpContext,
        string? q = null,
        Guid? categoryId = null,
        string? brand = null,
        long? minPriceMinor = null,
        long? maxPriceMinor = null,
        decimal? minRating = null,
        string? sortBy = null,
        string? cursor = null,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Result<SearchListingsResponse> result = await dispatcher
            .SendAsync(
                new SearchListingsQuery(
                    q,
                    categoryId,
                    brand,
                    minPriceMinor,
                    maxPriceMinor,
                    minRating,
                    sortBy,
                    cursor,
                    pageSize),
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
