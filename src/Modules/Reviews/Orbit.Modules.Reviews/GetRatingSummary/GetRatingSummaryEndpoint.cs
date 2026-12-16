using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.GetRatingSummary;

internal static class GetRatingSummaryEndpoint
{
    public static RouteHandlerBuilder MapGetRatingSummaryEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/products/{productId:guid}/rating-summary", HandleAsync)
            .WithName("GetProductRatingSummary")
            .RequireAuthorization(ReviewsPolicies.PublicRead)
            .Produces<GetRatingSummaryResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> HandleAsync(
        Guid productId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<GetRatingSummaryResponse> result = await dispatcher
            .SendAsync(new GetRatingSummaryRequest(productId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReviewsClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
