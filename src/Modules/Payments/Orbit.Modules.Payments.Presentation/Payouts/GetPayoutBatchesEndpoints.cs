using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Payouts.GetPayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.ListPayoutBatches;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Payouts;

internal static class GetPayoutBatchesEndpoints
{
    public static RouteGroupBuilder MapGetPayoutBatchesEndpoints(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/payout-batches", ListBatchesAsync)
            .WithName("ListPayoutBatches")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<IReadOnlyList<PayoutBatchDto>>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/payout-batches/{batchId:guid}", GetBatchByIdAsync)
            .WithName("GetPayoutBatch")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<PayoutBatchDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        return group;
    }

    private static async Task<IResult> ListBatchesAsync(
        [FromQuery] string? status,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<PayoutBatchDto>> result = await dispatcher
            .SendAsync(new ListPayoutBatchesQuery(status), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ToProblem(result.Error, httpContext);
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(result.Value);
    }

    private static async Task<IResult> GetBatchByIdAsync(
        Guid batchId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<PayoutBatchDto> result = await dispatcher
            .SendAsync(new GetPayoutBatchQuery(batchId), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ToProblem(result.Error, httpContext);
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(result.Value);
    }

    private static IResult ToProblem(Error error, HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}
