using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.ListProductReviews;

internal static class ListProductReviewsEndpoint
{
    public static RouteHandlerBuilder MapListProductReviewsEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/products/{productId:guid}", HandleAsync)
            .WithName("ListProductReviews")
            .RequireAuthorization(ReviewsPolicies.PublicRead)
            .Produces<ListProductReviewsResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> HandleAsync(
        Guid productId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<ListProductReviewsResponse> result = await dispatcher
            .SendAsync(new ListProductReviewsRequest(productId, page ?? 1, pageSize ?? 20), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReviewsClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
