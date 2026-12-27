using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Ads.Application.Placements.BookPlacement;
using Orbit.Modules.Ads.Application.Placements.CancelPlacement;
using Orbit.Modules.Ads.Application.Placements.GetActivePlacements;
using Orbit.Modules.Ads.Application.Placements.GetPlacementCalendar;
using Orbit.Modules.Ads.Application.Placements.GetPlacementSlots;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Presentation.Placements;

internal sealed record BookPlacementRequest(
    Guid SlotId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? CreativeUrl = null);

internal sealed record CancelPlacementRequest(
    string? Reason = null);

internal static class PlacementEndpoints
{
    public static RouteGroupBuilder MapPlacementEndpoints(this RouteGroupBuilder adsGroup)
    {
        ArgumentNullException.ThrowIfNull(adsGroup);

        adsGroup.MapGet("/placements", GetActivePlacementsAsync)
            .AllowAnonymous()
            .WithName("GetActivePlacements")
            .Produces<IReadOnlyList<PlacementBookingDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        adsGroup.MapGet("/placement-slots", GetPlacementSlotsAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("GetPlacementSlots")
            .Produces<IReadOnlyList<PlacementSlotDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        adsGroup.MapGet("/stores/{storeId:guid}/placements/calendar", GetPlacementCalendarAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("GetPlacementCalendar")
            .Produces<PlacementCalendarDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adsGroup.MapPost("/stores/{storeId:guid}/placements/bookings", BookPlacementAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .RequireIdempotencyKey()
            .RequireFailClosedRevocationCheck()
            .WithName("BookPlacement")
            .Produces<BookPlacementResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        adsGroup.MapPost("/stores/{storeId:guid}/placements/bookings/{bookingId:guid}/cancel", CancelPlacementAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("CancelPlacement")
            .Produces<CancelPlacementResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return adsGroup;
    }

    private static async Task<IResult> GetActivePlacementsAsync(
        [FromQuery(Name = "slotCode")] string? slotCode,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<PlacementBookingDto>> result = await dispatcher
            .SendAsync(new GetActivePlacementsQuery(slotCode ?? string.Empty), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> GetPlacementSlotsAsync(
        [FromQuery(Name = "activeOnly")] bool? activeOnly,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!AdsClaimsHelper.TryGetUserId(user, out _))
        {
            return AdsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<IReadOnlyList<PlacementSlotDto>> result = await dispatcher
            .SendAsync(new GetPlacementSlotsQuery(activeOnly ?? true), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> GetPlacementCalendarAsync(
        Guid storeId,
        [FromQuery(Name = "slotId")] Guid? slotId,
        [FromQuery(Name = "from")] DateTimeOffset? from,
        [FromQuery(Name = "to")] DateTimeOffset? to,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        GetPlacementCalendarQuery query = new(
            storeId,
            slotId ?? Guid.Empty,
            from ?? default,
            to ?? default);

        Result<PlacementCalendarDto> result = await dispatcher
            .SendAsync(query, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> BookPlacementAsync(
        Guid storeId,
        BookPlacementRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        string idempotencyKey = httpContext.GetRequiredIdempotencyKey();
        BookPlacementCommand command = new(
            request?.SlotId ?? Guid.Empty,
            storeId,
            request?.StartsAt ?? default,
            request?.EndsAt ?? default,
            request?.CreativeUrl,
            idempotencyKey);

        Result<BookPlacementResult> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Created(
                $"{AdsEndpoints.RoutePrefix}/stores/{storeId:D}/placements/bookings/{result.Value.BookingId:D}",
                result.Value)
            : result.ToIdempotentProblemResult(httpContext);
    }

    private static async Task<IResult> CancelPlacementAsync(
        Guid storeId,
        Guid bookingId,
        CancelPlacementRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        CancelPlacementCommand command = new(
            bookingId,
            storeId,
            AdsClaimsHelper.IsAdmin(user),
            request?.Reason);

        Result<CancelPlacementResult> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }
}
