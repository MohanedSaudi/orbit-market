using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Payouts.ReviewPayoutBatch;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Payouts;

internal static class ReviewPayoutBatchEndpoint
{
    public static RouteHandlerBuilder MapReviewPayoutBatchEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/payout-batches/{batchId:guid}/review", HandleAsync)
            .WithName("ReviewPayoutBatch")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<PayoutBatchDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        Guid batchId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid reviewerId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PayoutBatchDto> result = await dispatcher
            .SendAsync(new ReviewPayoutBatchCommand(batchId, reviewerId), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        return Results.Ok(result.Value);
    }
}
