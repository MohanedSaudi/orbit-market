using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Placements.CancelPlacement;

internal sealed record CancelPlacementCommand(
    Guid BookingId,
    Guid StoreId,
    bool CancelledByPlatform,
    string? Reason) : ICommand<CancelPlacementResult>;

internal sealed record CancelPlacementResult(
    Guid BookingId,
    long RefundMinorUnits,
    string CurrencyCode);
