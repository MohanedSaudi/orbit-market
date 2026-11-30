using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Security.RecordMfaEnrolled;

internal sealed class RecordMfaEnrolledCommandHandler(
    IUserProfileRepository userProfileRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    TimeProvider timeProvider,
    ILogger<RecordMfaEnrolledCommandHandler> logger) : ICommandHandler<RecordMfaEnrolledCommand>
{
    public async Task<Result> HandleAsync(
        RecordMfaEnrolledCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.record_mfa_enrolled");
        activity?.SetTag("orbit.identity.mfa.factor_type", request.FactorType);

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SecurityApplicationErrors.UserProfileNotFound;
        }

        Result<SecurityIncident> recordResult = SecurityIncident.RecordMfaEnrolled(
            profile.Id,
            request.FactorType,
            request.IpAddress,
            request.UserAgent,
            timeProvider);
        if (recordResult.IsFailure)
        {
            return recordResult.Error;
        }

        await securityIncidentRepository
            .AddAsync(recordResult.Value, cancellationToken)
            .ConfigureAwait(false);

        string normalizedFactor = request.FactorType.Trim();
        IdentityTelemetry.SecurityEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", SecurityEventTypes.MfaEnrolled),
            new KeyValuePair<string, object?>("factor_type", normalizedFactor));
        IdentityLog.MfaEnrolledRecorded(logger, profile.Id.Value, normalizedFactor);

        return Result.Success();
    }
}
