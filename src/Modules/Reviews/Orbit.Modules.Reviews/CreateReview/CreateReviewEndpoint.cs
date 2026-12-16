using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.CreateReview;

internal sealed record CreateReviewBody(
    Guid OrderLineId,
    int Rating,
    string? Title,
    string Body,
    string? AuthorDisplayName = null);

internal static class CreateReviewEndpoint
{
    public static RouteHandlerBuilder MapCreateReviewEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/", HandleAsync)
            .WithName("CreateReview")
            .RequireAuthorization(ReviewsPolicies.Authenticated)
            .Produces<CreateReviewResponse>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> HandleAsync(
        CreateReviewBody body,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!ReviewsClaimsHelper.TryGetUserId(httpContext.User, out Guid buyerId))
        {
            return ReviewsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        CreateReviewRequest command = new(
            buyerId,
            body.OrderLineId,
            body.Rating,
            body.Title,
            body.Body,
            body.AuthorDisplayName);

        Result<CreateReviewResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            int validationCode = string.Equals(result.Error.Code, ReviewErrors.VerifiedPurchaseRequired.Code, StringComparison.Ordinal)
                ? StatusCodes.Status422UnprocessableEntity
                : StatusCodes.Status400BadRequest;

            return ReviewsClaimsHelper.Problem(result.Error, httpContext, validationCode);
        }

        return Results.Created($"/api/v1/reviews/{result.Value.ReviewId:D}", result.Value);
    }
}
