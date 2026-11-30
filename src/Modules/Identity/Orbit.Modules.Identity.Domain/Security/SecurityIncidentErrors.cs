using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Security;

internal static class SecurityIncidentErrors
{
    public static readonly Error EventTypeRequired = Error.Validation(
        "Identity.SecurityEvent.EventTypeRequired",
        "Security event type is required.");

    public static readonly Error SummaryRequired = Error.Validation(
        "Identity.SecurityEvent.SummaryRequired",
        "Security event summary is required.");

    public static readonly Error ResolutionNoteRequired = Error.Validation(
        "Identity.SecurityIncident.ResolutionNoteRequired",
        "A resolution note is required to resolve a security incident.");

    public static readonly Error AlreadyResolved = Error.Conflict(
        "Identity.SecurityIncident.AlreadyResolved",
        "Security incident has already been resolved.");

    public static readonly Error FactorTypeRequired = Error.Validation(
        "Identity.SecurityEvent.FactorTypeRequired",
        "MFA factor type is required.");
}
