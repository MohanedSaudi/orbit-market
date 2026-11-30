using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal static class StoreErrors
{
    public static readonly Error OwnerRequired = Error.Conflict(
        "Vendors.Store.OwnerRequired",
        "A store must have at least one active owner.");

    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Vendors.Store.UnauthorizedStoreAction",
        "Only an active owner of this store can perform this action.");

    public static readonly Error ApplicationRequired = Error.Validation(
        "Vendors.Store.ApplicationRequired",
        "Approved vendor application id is required.");

    public static readonly Error OwnerUserRequired = Error.Validation(
        "Vendors.Store.OwnerUserRequired",
        "Owner user id is required.");

    public static readonly Error NameRequired = Error.Validation(
        "Vendors.Store.NameRequired",
        "Store name is required.");

    public static readonly Error NameTooLong = Error.Validation(
        "Vendors.Store.NameTooLong",
        $"Store name cannot exceed {Store.MaxNameLength} characters.");

    public static readonly Error SettingsRequired = Error.Validation(
        "Vendors.Store.SettingsRequired",
        "Store settings are required.");

    public static readonly Error PolicyTooLong = Error.Validation(
        "Vendors.Store.PolicyTooLong",
        $"Store policy cannot exceed {StoreSettings.MaxPolicyLength} characters.");

    public static readonly Error SupportContactTooLong = Error.Validation(
        "Vendors.Store.SupportContactTooLong",
        "Store support contact exceeds maximum allowed length.");

    public static readonly Error SuspensionReasonRequired = Error.Validation(
        "Vendors.Store.SuspensionReasonRequired",
        $"Suspension reason is required and cannot exceed {Store.MaxSuspensionReasonLength} characters.");

    public static readonly Error AlreadySuspended = Error.Conflict(
        "Vendors.Store.AlreadySuspended",
        "Store is already suspended.");

    public static readonly Error NotSuspended = Error.Conflict(
        "Vendors.Store.NotSuspended",
        "Store is not suspended.");

    public static readonly Error StoreSuspended = Error.Conflict(
        "Vendors.Store.Suspended",
        "Action is not allowed while the store is suspended.");

    public static readonly Error MemberEmailRequired = Error.Validation(
        "Vendors.Store.MemberEmailRequired",
        $"Member email is required and cannot exceed {StoreMember.MaxEmailLength} characters.");

    public static readonly Error MemberNotFound = Error.NotFound(
        "Vendors.Store.MemberNotFound",
        "Store member was not found in this store.");

    public static readonly Error MemberAlreadyExists = Error.Conflict(
        "Vendors.Store.MemberAlreadyExists",
        "User or email is already a member or invited to this store.");

    public static readonly Error InvitationNotPending = Error.Conflict(
        "Vendors.Store.InvitationNotPending",
        "Store invitation has already been accepted.");

    public static readonly Error InvitedUserMismatch = Error.Forbidden(
        "Vendors.Store.InvitedUserMismatch",
        "Invitation is bound to a different user.");
}
