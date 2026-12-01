using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Reservations;

internal static class ReservationErrors
{
    public static readonly Error EmptyLines = Error.Validation(
        "Inventory.Reservation.EmptyLines",
        "Reservation must include at least one line item.");

    public static readonly Error DuplicateSku = Error.Validation(
        "Inventory.Reservation.DuplicateSku",
        "Reservation cannot contain duplicate SKUs.");

    public static readonly Error InvalidOrderGroupId = Error.Validation(
        "Inventory.Reservation.InvalidOrderGroupId",
        "Order group identifier cannot be empty.");

    public static readonly Error InvalidBuyerId = Error.Validation(
        "Inventory.Reservation.InvalidBuyerId",
        "Buyer identifier cannot be empty.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Inventory.Reservation.InvalidQuantity",
        "Reservation line quantity must be at least 1.");

    public static readonly Error InvalidTtl = Error.Validation(
        "Inventory.Reservation.InvalidTtl",
        "Reservation TTL must be greater than zero and at most 24 hours.");

    public static readonly Error AlreadyCommitted = Error.Conflict(
        "Inventory.Reservation.AlreadyCommitted",
        "Reservation has already been committed.");

    public static readonly Error AlreadyReleased = Error.Conflict(
        "Inventory.Reservation.AlreadyReleased",
        "Reservation has already been released.");

    public static readonly Error AlreadyExpired = Error.Conflict(
        "Inventory.Reservation.AlreadyExpired",
        "Reservation has already expired.");

    public static readonly Error ReservationExpired = Error.Conflict(
        "Inventory.Reservation.Expired",
        "Reservation TTL has elapsed and it can no longer be committed.");

    public static readonly Error NotYetExpired = Error.Conflict(
        "Inventory.Reservation.NotYetExpired",
        "Reservation TTL has not yet elapsed.");

    public static readonly Error InvalidReleaseReason = Error.Validation(
        "Inventory.Reservation.InvalidReleaseReason",
        "Release reason is required and must not exceed 500 characters.");

    public static readonly Error ReservationNotFound = Error.NotFound(
        "Inventory.Reservation.NotFound",
        "Reservation was not found.");

    public static readonly Error AlreadyExists = Error.Conflict(
        "Inventory.Reservation.AlreadyExists",
        "A reservation already exists for this order group.");
}
