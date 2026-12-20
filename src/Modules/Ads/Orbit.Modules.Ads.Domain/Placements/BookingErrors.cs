using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements;

internal static class BookingErrors
{
    public static readonly Error SlotNotFound = Error.NotFound(
        "Ads.Placement.SlotNotFound",
        "Placement slot was not found.");

    public static readonly Error BookingNotFound = Error.NotFound(
        "Ads.Placement.BookingNotFound",
        "Placement booking was not found.");

    public static readonly Error SlotConflict = Error.Conflict(
        "Ads.Placement.SlotConflict",
        "Placement slot is already booked for overlapping dates.");

    public static readonly Error SlotInactive = Error.Validation(
        "Ads.Placement.SlotInactive",
        "Placement slot is not active for booking.");

    public static readonly Error InvalidSlot = Error.Validation(
        "Ads.Placement.InvalidSlot",
        "Placement slot configuration is invalid.");

    public static readonly Error InvalidStoreId = Error.Validation(
        "Ads.Placement.InvalidStoreId",
        "Store ID must be a valid non-empty identifier.");

    public static readonly Error InvalidDuration = Error.Validation(
        "Ads.Placement.InvalidDuration",
        "Booking period must be a whole number of days within the slot's allowed duration bounds.");

    public static readonly Error PeriodInPast = Error.Validation(
        "Ads.Placement.PeriodInPast",
        "Booking start time cannot be in the past.");

    public static readonly Error CalendarSlotMismatch = Error.Validation(
        "Ads.Placement.CalendarSlotMismatch",
        "Slot calendar does not match the target placement slot.");

    public static readonly Error AlreadyCancelled = Error.Conflict(
        "Ads.Placement.AlreadyCancelled",
        "Placement booking has already been cancelled.");

    public static readonly Error AlreadyExpired = Error.Conflict(
        "Ads.Placement.AlreadyExpired",
        "Placement booking has already expired.");

    public static readonly Error NotYetExpired = Error.Validation(
        "Ads.Placement.NotYetExpired",
        "Placement booking period has not ended yet.");

    public static readonly Error InvalidCreativeUrl = Error.Validation(
        "Ads.Placement.InvalidCreativeUrl",
        "Creative URL exceeds the maximum allowed length.");

    public static readonly Error Forbidden = Error.Forbidden(
        "Ads.Placement.Forbidden",
        "You are not authorized to manage this placement booking.");

    public static readonly Error StoreNotActive = Error.Forbidden(
        "Ads.Placement.StoreNotActive",
        "Store must be active to book a fixed placement.");
}
