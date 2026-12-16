using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Impersonation;

internal static class ImpersonationErrors
{
    public const string EventTypeStarted = "ImpersonationStarted";
    public const string EventTypeEnded = "ImpersonationEnded";

    public static readonly Error ActorSubjectRequired = Error.Validation(
        "Identity.Impersonation.ActorSubjectRequired",
        "Authenticated support agent identity is required.");

    public static readonly Error TargetUserIdRequired = Error.Validation(
        "Identity.Impersonation.TargetUserIdRequired",
        "Target buyer user id is required.");

    public static readonly Error ImpersonationIdRequired = Error.Validation(
        "Identity.Impersonation.ImpersonationIdRequired",
        "Impersonation session id is required.");

    public static readonly Error ReasonRequired = Error.Validation(
        "Identity.Impersonation.ReasonRequired",
        "A non-empty justification reason is required to start impersonation.");

    public static readonly Error ReasonTooLong = Error.Validation(
        "Identity.Impersonation.ReasonTooLong",
        "Impersonation reason cannot exceed 500 characters.");

    public static Error InvalidDuration(int maxMinutes) => Error.Validation(
        "Identity.Impersonation.InvalidDuration",
        $"Impersonation duration must be between 1 and {maxMinutes} minutes.");

    public static readonly Error ActorNotFound = Error.Unauthorized(
        "Identity.Impersonation.ActorNotFound",
        "Authenticated support agent profile was not found.");

    public static readonly Error ActorSuspended = Error.Forbidden(
        "Identity.Impersonation.ActorSuspended",
        "Suspended or inactive staff accounts cannot start impersonation.");

    public static readonly Error TargetNotFound = Error.NotFound(
        "Identity.Impersonation.TargetNotFound",
        "Target buyer profile was not found.");

    public static readonly Error TargetAnonymized = Error.Conflict(
        "Identity.Impersonation.TargetAnonymized",
        "Anonymized accounts cannot be impersonated.");

    public static readonly Error SelfImpersonationForbidden = Error.Conflict(
        "Identity.Impersonation.SelfImpersonationForbidden",
        "Support agents cannot impersonate their own account.");

    public static readonly Error TargetNotBuyer = Error.Forbidden(
        "Identity.Impersonation.TargetNotBuyer",
        "Impersonation is restricted to buyer accounts; privileged or vendor accounts cannot be impersonated.");
}
