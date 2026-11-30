using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Application.Applications;

internal static class ApplicationUseCaseErrors
{
    public static readonly Error ApplicationNotFound = Error.NotFound(
        "Vendors.Application.NotFound",
        "Vendor application was not found.");

    public static readonly Error ActiveApplicationAlreadyExists = Error.Conflict(
        "Vendors.Application.ActiveAlreadyExists",
        "Applicant already has an active or approved vendor application.");

    public static readonly Error AccessDenied = Error.Forbidden(
        "Vendors.Application.AccessDenied",
        "You do not have permission to view this vendor application.");

    public static readonly Error ApplicantProfileNotFound = Error.NotFound(
        "Vendors.Application.ApplicantProfileNotFound",
        "Applicant user profile was not found in Identity.");

    public static readonly Error ApplicantEmailUnavailable = Error.Validation(
        "Vendors.Application.ApplicantEmailUnavailable",
        "Applicant user profile must have a valid email address before approval.");

    public static readonly Error InvalidDocumentType = Error.Validation(
        "Vendors.Application.InvalidDocumentType",
        "Document type is not a supported application document type.");
}
