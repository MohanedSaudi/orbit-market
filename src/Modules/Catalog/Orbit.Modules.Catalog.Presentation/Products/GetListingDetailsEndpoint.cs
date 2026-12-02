using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class GetListingDetailsEndpoint
{
    public static RouteHandlerBuilder MapGetListingDetails(this RouteGroupBuilder group) =>
        group.MapGet("/listings/{listingId:guid}", HandleAsync)
            .RequireAuthorization(CatalogPolicies.PublicRead)
            .WithName("GetListingDetails")
            .Produces<GetListingDetailsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid listingId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<GetListingDetailsResponse> result = await dispatcher
            .SendAsync(new GetListingDetailsQuery(listingId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
