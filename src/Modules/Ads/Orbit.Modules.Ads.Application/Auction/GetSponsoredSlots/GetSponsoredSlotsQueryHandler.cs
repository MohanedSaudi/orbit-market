using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Auction.GetSponsoredSlots;

internal sealed class GetSponsoredSlotsQueryHandler(
    IAdsApi adsApi,
    TimeProvider timeProvider)
    : IQueryHandler<GetSponsoredSlotsQuery, IReadOnlyList<SponsoredSlotDto>>
{
    public async Task<Result<IReadOnlyList<SponsoredSlotDto>>> HandleAsync(
        GetSponsoredSlotsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        SponsoredSlotsRequestDto dto = new(
            request.Query,
            request.CategoryId,
            request.MaxSlots,
            timeProvider.GetUtcNow());

        IReadOnlyList<SponsoredSlotDto> slots = await adsApi
            .GetSponsoredSlotsAsync(dto, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(slots);
    }
}
