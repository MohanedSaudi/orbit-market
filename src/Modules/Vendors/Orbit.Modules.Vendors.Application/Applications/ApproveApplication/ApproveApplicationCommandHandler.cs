using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Applications.ApproveApplication;

internal sealed class ApproveApplicationCommandHandler(
    IVendorApplicationRepository applicationRepository,
    IStoreRepository storeRepository,
    IIdentityApi identityApi,
    IStoreActiveCache storeActiveCache,
    TimeProvider timeProvider,
    ILogger<ApproveApplicationCommandHandler> logger)
    : ICommandHandler<ApproveApplicationCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        ApproveApplicationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.approve_application");
        activity?.SetTag("orbit.vendors.application_id", request.ApplicationId);
        activity?.SetTag("orbit.vendors.reviewer_user_id", request.ReviewerUserId);

        VendorApplication? application = await applicationRepository
            .GetByIdAsync(VendorApplicationId.From(request.ApplicationId), cancellationToken)
            .ConfigureAwait(false);
        if (application is null)
        {
            return ApplicationUseCaseErrors.ApplicationNotFound;
        }

        if (application.Status == ApplicationStatus.Approved)
        {
            return ApplicationErrors.AlreadyApproved;
        }

        if (application.Status != ApplicationStatus.Pending)
        {
            return ApplicationErrors.NotPending;
        }

        UserProfileDto? applicantProfile = await identityApi
            .GetUserProfileAsync(application.ApplicantUserId, cancellationToken)
            .ConfigureAwait(false);
        if (applicantProfile is null)
        {
            return ApplicationUseCaseErrors.ApplicantProfileNotFound;
        }

        if (string.IsNullOrWhiteSpace(applicantProfile.Email))
        {
            return ApplicationUseCaseErrors.ApplicantEmailUnavailable;
        }

        StoreId storeId = StoreId.New(timeProvider);
        Result<Store> storeResult = Store.CreateFromApproval(
            application.Id,
            application.ApplicantUserId,
            applicantProfile.Email,
            application.BusinessName,
            application.BusinessNameAr,
            timeProvider,
            storeId);
        if (storeResult.IsFailure)
        {
            return storeResult.Error;
        }

        Result approveResult = application.Approve(request.ReviewerUserId, storeId, timeProvider);
        if (approveResult.IsFailure)
        {
            return approveResult.Error;
        }

        await storeRepository.AddAsync(storeResult.Value, cancellationToken).ConfigureAwait(false);
        storeActiveCache.Invalidate(storeId.Value);

        activity?.SetTag("orbit.vendors.store_id", storeId.Value);
        VendorsTelemetry.ApplicationActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "approve"),
            new KeyValuePair<string, object?>("outcome", "approved"));
        VendorsLog.ApplicationApproved(logger, application.Id.Value, request.ReviewerUserId, storeId.Value);

        return Result.Success(storeId.Value);
    }
}
