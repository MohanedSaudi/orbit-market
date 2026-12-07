using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;

internal sealed class RequestAccountDeletionCommandHandler(
    IUserProfileRepository userProfileRepository,
    IOptions<AccountDeletionOptions> options,
    TimeProvider timeProvider,
    ILogger<RequestAccountDeletionCommandHandler> logger)
    : ICommandHandler<RequestAccountDeletionCommand, RequestAccountDeletionResponse>
{
    public async Task<Result<RequestAccountDeletionResponse>> HandleAsync(
        RequestAccountDeletionCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.request_account_deletion");

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.ActorKeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            IdentityTelemetry.DeletionRequests.Add(1, new KeyValuePair<string, object?>("outcome", "not_found"));
            return UserProfileApplicationErrors.NotFound;
        }

        activity?.SetTag("orbit.identity.user_id", profile.Id.Value);

        Result result = profile.RequestDeletion(options.Value.GracePeriod, timeProvider);
        if (result.IsFailure)
        {
            IdentityTelemetry.DeletionRequests.Add(1, new KeyValuePair<string, object?>("outcome", result.Error.Code));
            return result.Error;
        }

        IdentityTelemetry.DeletionRequests.Add(1, new KeyValuePair<string, object?>("outcome", "requested"));
        IdentityLog.AccountDeletionRequested(logger, profile.Id.Value, profile.DeletionGraceEndsAt!.Value);

        return Result.Success(new RequestAccountDeletionResponse(
            profile.Id.Value,
            profile.Status.ToString(),
            profile.DeletionRequestedAt!.Value,
            profile.DeletionGraceEndsAt!.Value));
    }
}
