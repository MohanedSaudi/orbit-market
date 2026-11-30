namespace Orbit.Modules.Identity.Contracts.Dtos;

public sealed record UserProfileDto(
    Guid UserId,
    string KeycloakSubjectId,
    string? Email,
    string? PhoneNumber,
    string? DisplayName,
    bool EmailVerified,
    string Status,
    DateTimeOffset CreatedAt);
