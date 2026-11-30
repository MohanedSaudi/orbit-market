using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal static class UserProfileErrors
{
    public static readonly Error KeycloakSubjectRequired = Error.Validation(
        "Identity.UserProfile.KeycloakSubjectRequired",
        "Keycloak subject identifier is required.");

    public static readonly Error EmailRequired = Error.Validation(
        "Identity.Email.Required",
        "Email address is required.");

    public static readonly Error EmailTooLong = Error.Validation(
        "Identity.Email.TooLong",
        $"Email address cannot exceed {Email.MaxLength} characters.");

    public static readonly Error EmailInvalidFormat = Error.Validation(
        "Identity.Email.InvalidFormat",
        "Email address format is invalid.");

    public static readonly Error PhoneNumberRequired = Error.Validation(
        "Identity.PhoneNumber.Required",
        "Phone number is required.");

    public static readonly Error PhoneNumberInvalidFormat = Error.Validation(
        "Identity.PhoneNumber.InvalidFormat",
        "Phone number must be a valid E.164 or Egyptian mobile number.");

    public static readonly Error PhoneNumberInvalidEgyptianFormat = Error.Validation(
        "Identity.PhoneNumber.InvalidEgyptianFormat",
        "Egyptian phone number must match valid +20 mobile or landline format.");

    public static readonly Error InvalidDeletionGracePeriod = Error.Validation(
        "Identity.UserProfile.InvalidDeletionGracePeriod",
        "Account deletion grace period must be greater than zero.");

    public static readonly Error DeletionAlreadyRequested = Error.Conflict(
        "Identity.UserProfile.DeletionAlreadyRequested",
        "Account deletion has already been requested.");

    public static readonly Error DeletionNotRequested = Error.Conflict(
        "Identity.UserProfile.DeletionNotRequested",
        "Account cannot be anonymized before deletion is requested.");

    public static readonly Error DeletionGracePeriodNotElapsed = Error.Conflict(
        "Identity.UserProfile.DeletionGracePeriodNotElapsed",
        "Account cannot be anonymized before the deletion grace period elapses.");

    public static readonly Error AlreadyAnonymized = Error.Conflict(
        "Identity.UserProfile.AlreadyAnonymized",
        "Account has already been anonymized.");
}
