using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;

internal sealed class RegisterUserProfileCommandHandler(
    IUserProfileRepository userProfileRepository,
    IKeycloakUserProvisioner keycloakUserProvisioner,
    TimeProvider timeProvider,
    ILogger<RegisterUserProfileCommandHandler> logger) : ICommandHandler<RegisterUserProfileCommand, RegisterUserProfileResponse>
{
    public async Task<Result<RegisterUserProfileResponse>> HandleAsync(
        RegisterUserProfileCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string source = request.IsFromWebhook ? "webhook" : "api";
        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.register_user_profile");
        activity?.SetTag("orbit.identity.source", source);

        Result<Email> emailResult = Email.Create(request.Email);
        if (emailResult.IsFailure)
        {
            return emailResult.Error;
        }

        PhoneNumber? phoneNumber = null;
        if (!string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            Result<PhoneNumber> phoneResult = PhoneNumber.Create(request.PhoneNumber);
            if (phoneResult.IsFailure)
            {
                return phoneResult.Error;
            }

            phoneNumber = phoneResult.Value;
        }

        // Idempotent check for Keycloak webhook subject to prevent double-write race after API registration.
        if (request.IsFromWebhook && !string.IsNullOrWhiteSpace(request.KeycloakSubjectId))
        {
            UserProfile? bySubject = await userProfileRepository
                .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (bySubject is not null)
            {
                RecordSuppressedDuplicate(source);
                return Result.Success(RegisterUserProfileResponse.Accepted);
            }
        }

        // Strict anti-enumeration (US-IAM-01): existing email returns identical response without side effects.
        UserProfile? existingByEmail = await userProfileRepository
            .GetByEmailAsync(emailResult.Value, cancellationToken)
            .ConfigureAwait(false);
        if (existingByEmail is not null)
        {
            RecordSuppressedDuplicate(source);
            return Result.Success(RegisterUserProfileResponse.Accepted);
        }

        string keycloakSubjectId;
        if (request.IsFromWebhook)
        {
            if (string.IsNullOrWhiteSpace(request.KeycloakSubjectId))
            {
                return UserProfileErrors.KeycloakSubjectRequired;
            }

            keycloakSubjectId = request.KeycloakSubjectId.Trim();
        }
        else
        {
            Result<string> provisionResult = await keycloakUserProvisioner
                .CreateUnverifiedUserAsync(emailResult.Value.Value, request.Password!, request.DisplayName, cancellationToken)
                .ConfigureAwait(false);

            if (provisionResult.IsFailure)
            {
                // Race condition where account already exists in Keycloak: suppress identically to preserve anti-enumeration.
                if (provisionResult.Error.Type == ErrorType.Conflict)
                {
                    RecordSuppressedDuplicate(source);
                    return Result.Success(RegisterUserProfileResponse.Accepted);
                }

                return provisionResult.Error;
            }

            keycloakSubjectId = provisionResult.Value;
        }

        Result<UserProfile> profileResult = UserProfile.Register(
            keycloakSubjectId,
            emailResult.Value,
            request.DisplayName,
            phoneNumber,
            timeProvider);

        if (profileResult.IsFailure)
        {
            return profileResult.Error;
        }

        await userProfileRepository.AddAsync(profileResult.Value, cancellationToken).ConfigureAwait(false);

        IdentityTelemetry.Registrations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "created"),
            new KeyValuePair<string, object?>("source", source));
        IdentityLog.UserProfileRegistered(logger, profileResult.Value.Id.Value, source);

        return Result.Success(RegisterUserProfileResponse.Accepted);
    }

    private void RecordSuppressedDuplicate(string source)
    {
        IdentityTelemetry.Registrations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "suppressed_duplicate"),
            new KeyValuePair<string, object?>("source", source));
        IdentityLog.DuplicateRegistrationSuppressed(logger, source);
    }
}
