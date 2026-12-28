using System.Diagnostics;

using FluentValidation;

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

internal interface IAnonymizeUsersBatchClaimer
{
    Task<IReadOnlyList<UserId>> ClaimDueUserIdsAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}

internal sealed record AnonymizeDueUsersCommand(int BatchSize = 100) : ICommand<AnonymizeDueUsersResult>;

internal sealed record AnonymizeDueUsersResult(int AnonymizedCount);

internal sealed class AnonymizeDueUsersCommandValidator : AbstractValidator<AnonymizeDueUsersCommand>
{
    public const int MaxBatchSize = 1000;

    public AnonymizeDueUsersCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}

internal sealed class AnonymizeDueUsersCommandHandler(
    IAnonymizeUsersBatchClaimer batchClaimer,
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    IKeycloakSessionClient keycloakSessionClient,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> revocationOptions,
    TimeProvider timeProvider,
    ILogger<AnonymizeDueUsersCommandHandler> logger)
    : ICommandHandler<AnonymizeDueUsersCommand, AnonymizeDueUsersResult>
{
    public async Task<Result<AnonymizeDueUsersResult>> HandleAsync(
        AnonymizeDueUsersCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.anonymize_due_users_batch");
        activity?.SetTag("orbit.identity.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<UserId> claimedUserIds = await batchClaimer
            .ClaimDueUserIdsAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int anonymizedCount = 0;
        foreach (UserId userId in claimedUserIds)
        {
            Result result = await UserAnonymizer.AnonymizeAsync(
                userId,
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
                if (result.Error == UserProfileErrors.AlreadyAnonymized
                    || result.Error == UserProfileErrors.DeletionGracePeriodNotElapsed
                    || result.Error == UserProfileErrors.DeletionNotRequested)
                {
                    continue;
                }

                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                return result.Error;
            }

            anonymizedCount++;
        }

        activity?.SetTag("orbit.identity.anonymized_count", anonymizedCount);
        return Result.Success(new AnonymizeDueUsersResult(anonymizedCount));
    }
}
