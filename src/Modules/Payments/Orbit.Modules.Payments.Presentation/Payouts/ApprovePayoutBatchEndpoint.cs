using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Payouts.ApprovePayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.SendPayouts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Payouts;

internal static class ApprovePayoutBatchEndpoint
{
    public static RouteHandlerBuilder MapApprovePayoutBatchEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/payout-batches/{batchId:guid}/approve", HandleAsync)
            .WithName("ApprovePayoutBatch")
            .RequireAuthorization(PaymentsPolicies.PayoutApprovalStepUp)
            .RequireFailClosedRevocationCheck()
            .Produces<SendPayoutsResponse>(StatusCodes.Status200OK)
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
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid approverId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        // Tx 1: Enforce four-eyes approval and commit Approved state + PayoutBatchApproved outbox atomically.
        Result<PayoutBatchDto> approved = await dispatcher
            .SendAsync(new ApprovePayoutBatchCommand(batchId, approverId), cancellationToken)
            .ConfigureAwait(false);

        if (approved.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                approved.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        // Tx 2: Dispatch payouts with batch idempotency key; approval remains safely committed if bank call needs retry.
        Result<SendPayoutsResponse> dispatched = await dispatcher
            .SendAsync(new SendPayoutsCommand(batchId), cancellationToken)
            .ConfigureAwait(false);

        if (dispatched.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                dispatched.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        return Results.Ok(dispatched.Value);
    }
}
