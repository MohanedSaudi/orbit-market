using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.UserProfiles;

internal static class UserProfileApplicationErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Identity.UserProfile.NotFound",
        "User profile was not found.");

    public static readonly Error InvalidWebhookSignature = Error.Unauthorized(
        "Identity.Webhook.InvalidSignature",
        "Keycloak webhook signature or timestamp is invalid.");

    public static readonly Error InvalidWebhookPayload = Error.Validation(
        "Identity.Webhook.InvalidPayload",
        "Keycloak webhook payload is malformed.");

    public static readonly Error KeycloakProvisioningFailed = Error.Failure(
        "Identity.Keycloak.ProvisioningFailed",
        "Unable to complete identity provisioning.");
}
