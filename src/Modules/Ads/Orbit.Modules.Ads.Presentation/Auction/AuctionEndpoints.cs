using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Auction.GetSponsoredSlots;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Presentation.Auction;

internal static class AuctionEndpoints
{
    public static RouteGroupBuilder MapAuctionEndpoints(this RouteGroupBuilder adsGroup)
    {
        ArgumentNullException.ThrowIfNull(adsGroup);

        adsGroup.MapGet("/sponsored-slots", GetSponsoredSlotsAsync)
            .AllowAnonymous()
            .WithName("GetSponsoredSlots")
            .Produces<IReadOnlyList<SponsoredSlotDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return adsGroup;
    }

    private static async Task<IResult> GetSponsoredSlotsAsync(
        [FromQuery(Name = "q")] string? query,
        [FromQuery(Name = "categoryId")] Guid? categoryId,
        [FromQuery(Name = "maxSlots")] int? maxSlots,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GetSponsoredSlotsQuery request = new(
            query,
            categoryId,
            maxSlots ?? 3);

        Result<IReadOnlyList<SponsoredSlotDto>> result = await dispatcher
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }
}
