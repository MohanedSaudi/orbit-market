using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Application.Applications.RejectApplication;

internal sealed class RejectApplicationCommandHandler(
    IVendorApplicationRepository applicationRepository,
    TimeProvider timeProvider,
    ILogger<RejectApplicationCommandHandler> logger)
    : ICommandHandler<RejectApplicationCommand>
{
    public async Task<Result> HandleAsync(
        RejectApplicationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.reject_application");
        activity?.SetTag("orbit.vendors.application_id", request.ApplicationId);
        activity?.SetTag("orbit.vendors.reviewer_user_id", request.ReviewerUserId);

        VendorApplication? application = await applicationRepository
            .GetByIdAsync(VendorApplicationId.From(request.ApplicationId), cancellationToken)
            .ConfigureAwait(false);
        if (application is null)
        {
            return ApplicationUseCaseErrors.ApplicationNotFound;
        }

        Result rejectResult = application.Reject(request.ReviewerUserId, request.Reason, timeProvider);
        if (rejectResult.IsFailure)
        {
            return rejectResult.Error;
        }

        VendorsTelemetry.ApplicationActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "reject"),
            new KeyValuePair<string, object?>("outcome", "rejected"));
        VendorsLog.ApplicationRejected(logger, application.Id.Value, request.ReviewerUserId);

        return Result.Success();
    }
}
