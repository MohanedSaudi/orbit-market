using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;

internal sealed record VerifyEmailCommand(string KeycloakSubjectId) : ICommand;
