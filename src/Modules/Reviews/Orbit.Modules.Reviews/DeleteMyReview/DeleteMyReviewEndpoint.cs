using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.DeleteMyReview;

internal static class DeleteMyReviewEndpoint
{
    public static RouteHandlerBuilder MapDeleteMyReviewEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapDelete("/{reviewId:guid}", HandleAsync)
            .WithName("DeleteMyReview")
            .RequireAuthorization(ReviewsPolicies.Authenticated)
            .Produces<DeleteMyReviewResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> HandleAsync(
        Guid reviewId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!ReviewsClaimsHelper.TryGetUserId(httpContext.User, out Guid actorUserId))
        {
            return ReviewsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<DeleteMyReviewResponse> result = await dispatcher
            .SendAsync(new DeleteMyReviewRequest(reviewId, actorUserId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReviewsClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
