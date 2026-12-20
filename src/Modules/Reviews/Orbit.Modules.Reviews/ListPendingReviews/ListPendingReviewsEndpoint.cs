using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.ListPendingReviews;

internal static class ListPendingReviewsEndpoint
{
    public static RouteHandlerBuilder MapListPendingReviewsEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/pending", HandleAsync)
            .WithName("ListPendingReviews")
            .RequireAuthorization(ReviewsPolicies.Moderator)
            .Produces<ListPendingReviewsResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<ListPendingReviewsResponse> result = await dispatcher
            .SendAsync(new ListPendingReviewsRequest(page ?? 1, pageSize ?? 20), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReviewsClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
