using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Application.Applications.SubmitVendorApplication;

internal sealed class SubmitVendorApplicationCommandHandler(
    IVendorApplicationRepository applicationRepository,
    TimeProvider timeProvider,
    ILogger<SubmitVendorApplicationCommandHandler> logger)
    : ICommandHandler<SubmitVendorApplicationCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        SubmitVendorApplicationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.submit_application");
        activity?.SetTag("orbit.vendors.applicant_user_id", request.ApplicantUserId);

        bool hasActive = await applicationRepository
            .HasActiveApplicationForApplicantAsync(request.ApplicantUserId, cancellationToken)
            .ConfigureAwait(false);
        if (hasActive)
        {
            VendorsTelemetry.ApplicationActions.Add(
                1,
                new KeyValuePair<string, object?>("action", "submit"),
                new KeyValuePair<string, object?>("outcome", "conflict"));
            return ApplicationUseCaseErrors.ActiveApplicationAlreadyExists;
        }

        List<ApplicationDocument> documents = [];
        foreach (SubmitApplicationDocumentInput input in request.Documents ?? [])
        {
            if (!Enum.TryParse(input.DocumentType, ignoreCase: true, out DocumentType docType))
            {
                return ApplicationUseCaseErrors.InvalidDocumentType;
            }

            Result<ApplicationDocument> docResult = ApplicationDocument.Create(
                docType,
                input.FileName,
                input.StorageKey,
                input.ContentType,
                timeProvider);
            if (docResult.IsFailure)
            {
                return docResult.Error;
            }

            documents.Add(docResult.Value);
        }

        Result<VendorApplication> applicationResult = VendorApplication.SubmitNew(
            request.ApplicantUserId,
            request.BusinessName,
            request.BusinessNameAr,
            documents,
            timeProvider);
        if (applicationResult.IsFailure)
        {
            VendorsTelemetry.ApplicationActions.Add(
                1,
                new KeyValuePair<string, object?>("action", "submit"),
                new KeyValuePair<string, object?>("outcome", "validation_failed"));
            return applicationResult.Error;
        }

        VendorApplication application = applicationResult.Value;
        await applicationRepository.AddAsync(application, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.vendors.application_id", application.Id.Value);
        VendorsTelemetry.ApplicationActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "submit"),
            new KeyValuePair<string, object?>("outcome", "submitted"));
        VendorsLog.ApplicationSubmitted(logger, application.Id.Value, request.ApplicantUserId);

        return Result.Success(application.Id.Value);
    }
}
