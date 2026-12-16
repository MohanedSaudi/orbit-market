using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.ModerateReview;

internal sealed record ModerateReviewBody(bool Approve, string? Reason);

internal static class ModerateReviewEndpoint
{
    public static RouteHandlerBuilder MapModerateReviewEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/{reviewId:guid}/moderate", HandleAsync)
            .WithName("ModerateReview")
            .RequireAuthorization(ReviewsPolicies.Moderator)
            .Produces<ModerateReviewResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> HandleAsync(
        Guid reviewId,
        ModerateReviewBody body,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!ReviewsClaimsHelper.TryGetUserId(httpContext.User, out Guid moderatorUserId))
        {
            return ReviewsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ModerateReviewResponse> result = await dispatcher
            .SendAsync(new ModerateReviewRequest(reviewId, moderatorUserId, body.Approve, body.Reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReviewsClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
