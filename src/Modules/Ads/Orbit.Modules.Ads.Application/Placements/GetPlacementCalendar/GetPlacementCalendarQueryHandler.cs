using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetPlacementCalendar;

internal sealed class GetPlacementCalendarQueryHandler(IAdsReadStore readStore)
    : IQueryHandler<GetPlacementCalendarQuery, PlacementCalendarDto>
{
    public async Task<Result<PlacementCalendarDto>> HandleAsync(
        GetPlacementCalendarQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<PlacementBookingDto> bookings = await readStore
            .GetPlacementCalendarAsync(request.SlotId, request.From, request.To, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(new PlacementCalendarDto(bookings));
    }
}
