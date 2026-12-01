using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Application.Stores;

internal static class StoreUseCaseErrors
{
    public static readonly Error StoreNotFound = Error.NotFound(
        "Vendors.Store.NotFound",
        "Store was not found.");

    public static readonly Error InvalidMemberRole = Error.Validation(
        "Vendors.Store.InvalidMemberRole",
        "Store member role must be 'Owner' or 'Staff'.");

    public static readonly Error UserProfileNotFound = Error.NotFound(
        "Vendors.Store.UserProfileNotFound",
        "User profile was not found in Identity.");

    public static readonly Error UserEmailUnavailable = Error.Validation(
        "Vendors.Store.UserEmailUnavailable",
        "User profile must have a valid email address.");
}
