using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.Sessions;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;

internal sealed class AnonymizeUserCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    IKeycloakSessionClient keycloakSessionClient,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> revocationOptions,
    TimeProvider timeProvider,
    ILogger<AnonymizeUserCommandHandler> logger) : ICommandHandler<AnonymizeUserCommand>
{
    public async Task<Result> HandleAsync(AnonymizeUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.anonymize_user");
        activity?.SetTag("orbit.identity.user_id", request.UserId);

        Result result = await UserAnonymizer.AnonymizeAsync(
            UserId.From(request.UserId),
            userProfileRepository,
            userSessionRepository,
            securityIncidentRepository,
            keycloakSessionClient,
            keycloakRoleSynchronizer,
            sessionRevocationStore,
            notBeforeStore,
            revocationOptions.Value,
            timeProvider,
            logger,
            cancellationToken).ConfigureAwait(false);

        if (result.IsFailure)
        {
            IdentityTelemetry.UserAnonymizations.Add(
                1,
                new KeyValuePair<string, object?>("outcome", result.Error.Code));
        }

        return result;
    }
}
