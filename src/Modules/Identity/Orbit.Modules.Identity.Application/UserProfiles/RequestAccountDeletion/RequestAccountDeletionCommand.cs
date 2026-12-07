using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;

internal sealed record RequestAccountDeletionCommand(string ActorKeycloakSubjectId)
    : ICommand<RequestAccountDeletionResponse>;

internal sealed record RequestAccountDeletionResponse(
    Guid UserId,
    string Status,
    DateTimeOffset DeletionRequestedAt,
    DateTimeOffset DeletionGraceEndsAt);
