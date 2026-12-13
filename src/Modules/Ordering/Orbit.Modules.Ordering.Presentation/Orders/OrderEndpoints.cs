using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CancelOrder;
using Orbit.Modules.Ordering.Application.Orders.CancelOrderLine;
using Orbit.Modules.Ordering.Application.Orders.ConfirmSubOrder;
using Orbit.Modules.Ordering.Application.Orders.GetOrderTimeline;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;
using Orbit.Modules.Ordering.Application.Orders.PackSubOrder;
using Orbit.Modules.Ordering.Presentation.Carts;

namespace Orbit.Modules.Ordering.Presentation.Orders;

internal static class OrderEndpoints
{
    public static RouteGroupBuilder MapOrderEndpoints(this RouteGroupBuilder orderingGroup)
    {
        // Per AR-04, internal lifecycle commands (MarkShipped, MarkDelivered, CloseReturnWindow) are never exposed over HTTP.
        RouteGroupBuilder ordersGroup = orderingGroup.MapGroup("/orders");

        ordersGroup.MapPost("/{subOrderId:guid}/confirm", ConfirmSubOrderAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("ConfirmSubOrder")
            .Produces<SubOrderTransitionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        ordersGroup.MapPost("/{subOrderId:guid}/pack", PackSubOrderAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("PackSubOrder")
            .Produces<SubOrderTransitionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        ordersGroup.MapPost("/{subOrderId:guid}/cancel", CancelOrderAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("CancelOrder")
            .Produces<CancelOrderResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        ordersGroup.MapPost("/{subOrderId:guid}/lines/{orderLineId:guid}/cancel", CancelOrderLineAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("CancelOrderLine")
            .Produces<CancelOrderLineResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        ordersGroup.MapGet(string.Empty, ListBuyerOrdersAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("ListBuyerOrders")
            .Produces<ListBuyerOrdersResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        ordersGroup.MapGet("/{subOrderId:guid}/timeline", GetOrderTimelineAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("GetOrderTimeline")
            .Produces<GetOrderTimelineResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        orderingGroup.MapGet("/stores/{storeId:guid}/pick-list", ListVendorPickListAsync)
            .RequireAuthorization(OrderingPolicies.StoreMember)
            .WithName("ListVendorPickList")
            .Produces<ListVendorPickListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return ordersGroup;
    }

    private static async Task<IResult> ConfirmSubOrderAsync(
        Guid subOrderId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<SubOrderTransitionResponse> result = await dispatcher
            .SendAsync(new ConfirmSubOrderCommand(subOrderId, actorUserId), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> PackSubOrderAsync(
        Guid subOrderId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<SubOrderTransitionResponse> result = await dispatcher
            .SendAsync(new PackSubOrderCommand(subOrderId, actorUserId), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> CancelOrderAsync(
        Guid subOrderId,
        CancelOrderRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CancelOrderResponse> result = await dispatcher
            .SendAsync(
                new CancelOrderCommand(
                    subOrderId,
                    actorUserId,
                    user.IsInRole("Admin"),
                    request?.Reason ?? string.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure &&
            string.Equals(
                result.Error.Code,
                OrderUseCaseErrors.CannotCancelAfterShipmentErrorCode,
                StringComparison.Ordinal))
        {
            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path);
            problem.Extensions["returnFlowUrl"] = $"/api/v1/ordering/orders/{subOrderId:D}/returns";
            return Results.Problem(problem);
        }

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> CancelOrderLineAsync(
        Guid subOrderId,
        Guid orderLineId,
        CancelOrderRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CancelOrderLineResponse> result = await dispatcher
            .SendAsync(
                new CancelOrderLineCommand(
                    subOrderId,
                    orderLineId,
                    actorUserId,
                    user.IsInRole("Admin"),
                    request?.Reason ?? string.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure &&
            string.Equals(
                result.Error.Code,
                OrderUseCaseErrors.CannotCancelAfterShipmentErrorCode,
                StringComparison.Ordinal))
        {
            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path);
            problem.Extensions["returnFlowUrl"] = $"/api/v1/ordering/orders/{subOrderId:D}/returns";
            return Results.Problem(problem);
        }

        return ToHttpResult(result, httpContext);
    }

    internal sealed record CancelOrderRequest(string Reason);

    private static async Task<IResult> ListVendorPickListAsync(
        Guid storeId,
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

        Result<ListVendorPickListResponse> result = await dispatcher
            .SendAsync(
                new ListVendorPickListQuery(storeId, actorUserId, user.IsInRole("Admin"), limit ?? 50),
                cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> ListBuyerOrdersAsync(
        string? status,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid buyerId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<ListBuyerOrdersResponse> result = await dispatcher
            .SendAsync(new ListBuyerOrdersQuery(buyerId, status, limit ?? 50), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> GetOrderTimelineAsync(
        Guid subOrderId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<GetOrderTimelineResponse> result = await dispatcher
            .SendAsync(
                new GetOrderTimelineQuery(subOrderId, actorUserId, user.IsInRole("Admin")),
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
}
