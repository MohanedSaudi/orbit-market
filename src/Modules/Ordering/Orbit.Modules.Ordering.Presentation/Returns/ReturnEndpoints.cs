using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Application.Returns.ApproveReturn;
using Orbit.Modules.Ordering.Application.Returns.CompleteReturn;
using Orbit.Modules.Ordering.Application.Returns.GetReturn;
using Orbit.Modules.Ordering.Application.Returns.ListVendorReturns;
using Orbit.Modules.Ordering.Application.Returns.RejectReturn;
using Orbit.Modules.Ordering.Application.Returns.RequestReturn;
using Orbit.Modules.Ordering.Presentation.Carts;

namespace Orbit.Modules.Ordering.Presentation.Returns;

internal static class ReturnEndpoints
{
    public static RouteGroupBuilder MapReturnEndpoints(this RouteGroupBuilder orderingGroup)
    {
        orderingGroup.MapPost("/orders/{subOrderId:guid}/returns", RequestReturnAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("RequestReturn")
            .Produces<ReturnRequestResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        RouteGroupBuilder returnsGroup = orderingGroup.MapGroup("/returns");

        returnsGroup.MapPost("/{returnRequestId:guid}/approve", ApproveReturnAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("ApproveReturn")
            .Produces<ReturnRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        returnsGroup.MapPost("/{returnRequestId:guid}/reject", RejectReturnAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("RejectReturn")
            .Produces<ReturnRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        returnsGroup.MapPost("/{returnRequestId:guid}/complete", CompleteReturnAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("CompleteReturn")
            .Produces<ReturnRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        returnsGroup.MapGet("/{returnRequestId:guid}", GetReturnAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("GetReturn")
            .Produces<ReturnRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        orderingGroup.MapGet("/stores/{storeId:guid}/returns", ListVendorReturnsAsync)
            .RequireAuthorization(OrderingPolicies.StoreMember)
            .WithName("ListVendorReturns")
            .Produces<ListVendorReturnsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return returnsGroup;
    }

    private static async Task<IResult> RequestReturnAsync(
        Guid subOrderId,
        RequestReturnRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ReturnRequestResponse> result = await dispatcher
            .SendAsync(
                new RequestReturnCommand(
                    subOrderId,
                    actorUserId,
                    user.IsInRole("Admin"),
                    request?.Reason ?? string.Empty,
                    request?.Details,
                    request?.PhotoUrls),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path);

            if (string.Equals(result.Error.Code, ReturnUseCaseErrors.ReturnWindowClosedErrorCode, StringComparison.Ordinal)
                && ReturnUseCaseErrors.TryExtractWindowDeadline(result.Error.Description, out int windowDays, out DateTimeOffset closedAt))
            {
                problem.Extensions["returnWindowDays"] = windowDays;
                problem.Extensions["returnWindowClosesAt"] = closedAt.ToUniversalTime().ToString("O");
            }

            return Results.Problem(problem);
        }

        return Results.Created($"/api/v1/ordering/returns/{result.Value.ReturnRequestId:D}", result.Value);
    }

    private static async Task<IResult> ApproveReturnAsync(
        Guid returnRequestId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ReturnRequestResponse> result = await dispatcher
            .SendAsync(
                new ApproveReturnCommand(returnRequestId, actorUserId, user.IsInRole("Admin")),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> RejectReturnAsync(
        Guid returnRequestId,
        RejectReturnRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ReturnRequestResponse> result = await dispatcher
            .SendAsync(
                new RejectReturnCommand(
                    returnRequestId,
                    actorUserId,
                    user.IsInRole("Admin"),
                    request?.RejectionReason ?? string.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> CompleteReturnAsync(
        Guid returnRequestId,
        CompleteReturnRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ReturnRequestResponse> result = await dispatcher
            .SendAsync(
                new CompleteReturnCommand(
                    returnRequestId,
                    actorUserId,
                    user.IsInRole("Admin"),
                    request?.RefundAmountMinorUnits,
                    request?.ResolutionNote),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> GetReturnAsync(
        Guid returnRequestId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ReturnRequestResponse> result = await dispatcher
            .SendAsync(
                new GetReturnQuery(returnRequestId, actorUserId, user.IsInRole("Admin")),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> ListVendorReturnsAsync(
        Guid storeId,
        string? status,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ListVendorReturnsResponse> result = await dispatcher
            .SendAsync(
                new ListVendorReturnsQuery(storeId, actorUserId, user.IsInRole("Admin"), status, limit ?? 50),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static IResult ToHttpResult<T>(Result<T> result, HttpContext httpContext) =>
        result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));

    internal sealed record RequestReturnRequest(
        string Reason,
        string? Details = null,
        IReadOnlyList<string>? PhotoUrls = null);

    internal sealed record RejectReturnRequest(string RejectionReason);

    internal sealed record CompleteReturnRequest(
        long? RefundAmountMinorUnits = null,
        string? ResolutionNote = null);
}
