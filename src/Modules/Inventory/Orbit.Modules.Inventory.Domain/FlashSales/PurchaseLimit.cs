using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal sealed record PurchaseLimit
{
    public const int MaxAllowedPerBuyer = 1000;

    private PurchaseLimit(int maxPerBuyer)
    {
        MaxPerBuyer = maxPerBuyer;
    }

    public int MaxPerBuyer { get; }

    public static Result<PurchaseLimit> Create(int maxPerBuyer) =>
        maxPerBuyer is < 1 or > MaxAllowedPerBuyer
            ? FlashSaleErrors.InvalidPurchaseLimit
            : Result.Success(new PurchaseLimit(maxPerBuyer));

    public bool CanReserve(int alreadyReservedByBuyer, Quantity requested)
    {
        ArgumentNullException.ThrowIfNull(requested);

        return alreadyReservedByBuyer >= 0
               && !requested.IsZero
               && (long)alreadyReservedByBuyer + requested.Value <= MaxPerBuyer;
    }
}
