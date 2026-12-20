using System.Diagnostics;
using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.CreateReview;
using Orbit.Modules.Reviews.DeleteMyReview;
using Orbit.Modules.Reviews.GetRatingSummary;
using Orbit.Modules.Reviews.ListPendingReviews;
using Orbit.Modules.Reviews.ListProductReviews;
using Orbit.Modules.Reviews.ModerateReview;

namespace Orbit.Modules.Reviews;

public static class ReviewsPolicies
{
    public const string Authenticated = "Reviews.Authenticated";
    public const string Moderator = "Reviews.Moderator";
    public const string PublicRead = "Reviews.PublicRead";
}

internal static class ReviewsClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        Problem(
            Error.Unauthorized("Reviews.Unauthenticated", "Authenticated user identifier claim is missing or invalid."),
            httpContext);

    public static IResult Problem(
        Error error,
        HttpContext httpContext,
        int validationStatusCode = StatusCodes.Status400BadRequest) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
            instance: httpContext.Request.Path,
            validationStatusCode: validationStatusCode));
}

public static class ReviewsAuthorizationExtensions
{
    public static IServiceCollection AddReviewsAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(ReviewsPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(ReviewsPolicies.Moderator, policy => policy.RequireAuthenticatedUser().RequireRole("Admin", "Moderator"))
            .AddPolicy(ReviewsPolicies.PublicRead, policy => policy.RequireAssertion(_ => true));

        return services;
    }
}

public static class ReviewsEndpoints
{
    public static RouteGroupBuilder MapReviewsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/reviews")
            .WithTags("Reviews");

        group.MapCreateReviewEndpoint();
        group.MapModerateReviewEndpoint();
        group.MapListPendingReviewsEndpoint();
        group.MapListProductReviewsEndpoint();
        group.MapGetRatingSummaryEndpoint();
        group.MapDeleteMyReviewEndpoint();

        return group;
    }
}
