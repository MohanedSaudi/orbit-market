using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Placements.BookPlacement;

internal sealed record BookPlacementCommand(
    Guid SlotId,
    Guid StoreId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? CreativeUrl,
    string IdempotencyKey) : ICommand<BookPlacementResult>, IIdempotentCommand
{
    public string IdempotencyScope => $"ads:placement:book:{StoreId:N}";
}

internal sealed record BookPlacementResult(
    Guid BookingId,
    Guid SlotId,
    Guid StoreId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long TotalFeeMinorUnits,
    string CurrencyCode,
    long WalletBalanceAfterMinorUnits);
