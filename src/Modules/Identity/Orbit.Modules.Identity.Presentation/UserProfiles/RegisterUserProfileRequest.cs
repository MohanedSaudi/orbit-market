namespace Orbit.Modules.Identity.Presentation.UserProfiles;

internal sealed record RegisterUserProfileRequest(
    string Email,
    string Password,
    string? DisplayName,
    string? PhoneNumber);
