namespace Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

internal sealed record GetMyProfileResponse(
    Guid UserId,
    string KeycloakSubjectId,
    string? Email,
    string? PhoneNumber,
    string? DisplayName,
    bool EmailVerified,
    DateTimeOffset? EmailVerifiedAt,
    string Status,
    DateTimeOffset CreatedAt);
