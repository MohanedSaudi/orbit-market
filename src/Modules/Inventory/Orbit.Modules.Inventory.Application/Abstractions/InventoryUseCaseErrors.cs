using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal static class InventoryUseCaseErrors
{
    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Inventory.Stock.UnauthorizedStoreAction",
        "The caller is not authorized to adjust stock for this store.");

    public static readonly Error InvalidAdjustmentReason = Error.Validation(
        "Inventory.Stock.InvalidAdjustmentReason",
        "Adjustment reason is not recognized.");
}
