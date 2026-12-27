using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateReturnShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.ListVendorShipments;
using Orbit.Modules.Fulfillment.Application.Shipments.ReceiveReturn;
using Orbit.Modules.Fulfillment.Application.Shipments.TrackShipment;

namespace Orbit.Modules.Fulfillment.Presentation.Shipments;

internal sealed record CreateShipmentRequest(
    Guid SubOrderId,
    string? CarrierCode = null,
    string? ManualTrackingNumber = null);

internal sealed record CreateReturnShipmentRequest(
    Guid SubOrderId,
    string? CarrierCode = null,
    string? ManualTrackingNumber = null);

internal sealed record ReceiveReturnRequest(
    string? ScanEventId = null,
    string? WarehouseLocation = null,
    string? Notes = null);

internal static class ShipmentEndpoints
{
    private static readonly Error UnauthenticatedError =
        Error.Unauthorized("Fulfillment.Unauthenticated", "Authentication is required.");

    public static RouteGroupBuilder MapShipmentEndpoints(this RouteGroupBuilder fulfillmentGroup)
    {
        ArgumentNullException.ThrowIfNull(fulfillmentGroup);

        fulfillmentGroup.MapPost("/shipments", CreateShipmentAsync)
            .RequireAuthorization(FulfillmentPolicies.Authenticated)
            .WithName("CreateShipment")
            .Produces<CreateShipmentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        fulfillmentGroup.MapPost("/shipments/returns", CreateReturnShipmentAsync)
            .RequireAuthorization(FulfillmentPolicies.Authenticated)
            .WithName("CreateReturnShipment")
            .Produces<CreateReturnShipmentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        fulfillmentGroup.MapPost("/shipments/{shipmentId:guid}/receive-return", ReceiveReturnAsync)
            .RequireAuthorization(FulfillmentPolicies.Authenticated)
            .WithName("ReceiveReturn")
            .Produces<ReceiveReturnResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        fulfillmentGroup.MapGet("/shipments/{shipmentId:guid}/tracking", TrackShipmentAsync)
            .RequireAuthorization(FulfillmentPolicies.Authenticated)
            .WithName("TrackShipment")
            .Produces<TrackShipmentResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        fulfillmentGroup.MapGet("/stores/{storeId:guid}/shipments", ListVendorShipmentsAsync)
            .RequireAuthorization(FulfillmentPolicies.Authenticated)
            .WithName("ListVendorShipments")
            .Produces<ListVendorShipmentsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return fulfillmentGroup;
    }

    private static async Task<IResult> CreateShipmentAsync(
        CreateShipmentRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        CreateShipmentCommand command = new(
            request?.SubOrderId ?? Guid.Empty,
            actorUserId,
            user.IsInRole("Admin"),
            request?.CarrierCode,
            request?.ManualTrackingNumber);

        Result<CreateShipmentResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Created($"{FulfillmentEndpoints.RoutePrefix}/shipments/{result.Value.ShipmentId:D}/tracking", result.Value)
            : ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> CreateReturnShipmentAsync(
        CreateReturnShipmentRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        CreateReturnShipmentCommand command = new(
            request?.SubOrderId ?? Guid.Empty,
            actorUserId,
            user.IsInRole("Admin"),
            request?.CarrierCode,
            request?.ManualTrackingNumber);

        Result<CreateReturnShipmentResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Created($"{FulfillmentEndpoints.RoutePrefix}/shipments/{result.Value.ShipmentId:D}/tracking", result.Value)
            : ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> ReceiveReturnAsync(
        Guid shipmentId,
        ReceiveReturnRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        ReceiveReturnCommand command = new(
            shipmentId,
            actorUserId,
            user.IsInRole("Admin"),
            request?.ScanEventId,
            request?.WarehouseLocation,
            request?.Notes);

        Result<ReceiveReturnResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> TrackShipmentAsync(
        Guid shipmentId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        Result<TrackShipmentResponse> result = await dispatcher
            .SendAsync(new TrackShipmentQuery(shipmentId, actorUserId, user.IsInRole("Admin")), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> ListVendorShipmentsAsync(
        Guid storeId,
        string? status,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        Result<ListVendorShipmentsResponse> result = await dispatcher
            .SendAsync(
                new ListVendorShipmentsQuery(storeId, actorUserId, user.IsInRole("Admin"), status, limit ?? 50),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : ToProblemResult(result.Error, httpContext);
    }

    private static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirstValue("user_id")
            ?? user.FindFirstValue("sub")
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    private static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        ToProblemResult(UnauthenticatedError, httpContext);

    private static IResult ToProblemResult(Error error, HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}
