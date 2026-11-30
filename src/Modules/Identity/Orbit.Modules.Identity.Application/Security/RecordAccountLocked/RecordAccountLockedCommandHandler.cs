using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Security.RecordAccountLocked;

internal sealed class RecordAccountLockedCommandHandler(
    IUserProfileRepository userProfileRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    TimeProvider timeProvider,
    ILogger<RecordAccountLockedCommandHandler> logger) : ICommandHandler<RecordAccountLockedCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        RecordAccountLockedCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.record_account_locked");

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SecurityApplicationErrors.UserProfileNotFound;
        }

        Result<SecurityIncident> incidentResult = SecurityIncident.RecordAccountLocked(
            profile.Id,
            request.Reason,
            request.IpAddress,
            timeProvider);
        if (incidentResult.IsFailure)
        {
            return incidentResult.Error;
        }

        SecurityIncident incident = incidentResult.Value;
        await securityIncidentRepository
            .AddAsync(incident, cancellationToken)
            .ConfigureAwait(false);

        IdentityTelemetry.SecurityIncidents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", SecurityEventTypes.AccountLocked),
            new KeyValuePair<string, object?>("severity", incident.Severity.ToString()));
        IdentityLog.AccountLockedRecorded(logger, profile.Id.Value, incident.Id.Value);

        return Result.Success(incident.Id.Value);
    }
}
