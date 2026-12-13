using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Returns;

internal static class ReturnErrors
{
    public static readonly Error InvalidShipmentId = Error.Validation(
        "Inventory.Returns.InvalidShipmentId",
        "Shipment id must not be empty.");

    public static readonly Error InvalidSubOrderId = Error.Validation(
        "Inventory.Returns.InvalidSubOrderId",
        "Sub-order id must not be empty.");

    public static readonly Error InvalidStoreId = Error.Validation(
        "Inventory.Returns.InvalidStoreId",
        "Store id must not be empty.");

    public static readonly Error InvalidActorId = Error.Validation(
        "Inventory.Returns.InvalidActorId",
        "Actor user id must not be empty.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Inventory.Returns.InvalidQuantity",
        "Inspected quantity must be greater than zero.");

    public static readonly Error InvalidCondition = Error.Validation(
        "Inventory.Returns.InvalidCondition",
        "Item condition must be 'Good' or 'Damaged'.");

    public static readonly Error NotesTooLong = Error.Validation(
        "Inventory.Returns.NotesTooLong",
        $"Inspection notes must not exceed {InspectionResult.MaxNotesLength} characters.");

    public static readonly Error ReturnNotReceived = Error.NotFound(
        "Inventory.Returns.ReturnNotReceived",
        "No received return shipment was found for this sub-order.");

    public static readonly Error AlreadyInspected = Error.Conflict(
        "Inventory.Returns.AlreadyInspected",
        "This returned shipment has already been inspected.");

    public static readonly Error StockItemStoreMismatch = Error.Forbidden(
        "Inventory.Returns.StockItemStoreMismatch",
        "The stock item does not belong to the store that received this return.");
}
