using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;

internal sealed record RegisterUserProfileCommand(
    string Email,
    string? Password,
    string? DisplayName,
    string? PhoneNumber,
    string? KeycloakSubjectId = null,
    bool IsFromWebhook = false) : ICommand<RegisterUserProfileResponse>;

internal sealed record RegisterUserProfileResponse(string Message)
{
    public const string AcceptedMessage = "If the email is eligible, a verification email has been sent.";

    public static RegisterUserProfileResponse Accepted { get; } = new(AcceptedMessage);
}
