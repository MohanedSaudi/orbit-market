using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;

internal sealed class VerifyEmailCommandHandler(
    IUserProfileRepository userProfileRepository,
    TimeProvider timeProvider,
    ILogger<VerifyEmailCommandHandler> logger) : ICommandHandler<VerifyEmailCommand>
{
    public async Task<Result> HandleAsync(VerifyEmailCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.verify_email");

        string trimmedSubject = request.KeycloakSubjectId.Trim();
        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(trimmedSubject, cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            IdentityTelemetry.EmailVerifications.Add(1, new KeyValuePair<string, object?>("outcome", "not_found"));
            IdentityLog.EmailVerificationProfileNotFound(logger);
            return UserProfileApplicationErrors.NotFound;
        }

        bool wasAlreadyVerified = profile.EmailVerified;
        Result result = profile.VerifyEmail(timeProvider);
        if (result.IsFailure)
        {
            return result;
        }

        if (wasAlreadyVerified)
        {
            IdentityTelemetry.EmailVerifications.Add(1, new KeyValuePair<string, object?>("outcome", "already_verified"));
            IdentityLog.EmailAlreadyVerified(logger, profile.Id.Value);
        }
        else
        {
            IdentityTelemetry.EmailVerifications.Add(1, new KeyValuePair<string, object?>("outcome", "verified"));
            IdentityLog.EmailVerified(logger, profile.Id.Value);
        }

        return Result.Success();
    }
}
