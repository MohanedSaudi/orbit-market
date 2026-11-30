using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Applications;

internal static class ApplicationErrors
{
    public static readonly Error ApplicantUserRequired = Error.Validation(
        "Vendors.Application.ApplicantUserRequired",
        "Applicant user id is required.");

    public static readonly Error BusinessNameRequired = Error.Validation(
        "Vendors.Application.BusinessNameRequired",
        "Business name is required.");

    public static readonly Error BusinessNameTooLong = Error.Validation(
        "Vendors.Application.BusinessNameTooLong",
        $"Business name cannot exceed {VendorApplication.MaxBusinessNameLength} characters.");

    public static readonly Error InvalidDocumentFileName = Error.Validation(
        "Vendors.Application.InvalidDocumentFileName",
        $"Document file name is required and cannot exceed {ApplicationDocument.MaxFileNameLength} characters.");

    public static readonly Error InvalidDocumentStorageKey = Error.Validation(
        "Vendors.Application.InvalidDocumentStorageKey",
        $"Document storage key is required and cannot exceed {ApplicationDocument.MaxStorageKeyLength} characters.");

    public static readonly Error InvalidDocumentContentType = Error.Validation(
        "Vendors.Application.InvalidDocumentContentType",
        $"Document content type is required and cannot exceed {ApplicationDocument.MaxContentTypeLength} characters.");

    public static readonly Error CannotModifyAfterSubmission = Error.Conflict(
        "Vendors.Application.CannotModifyAfterSubmission",
        "Application cannot be modified after submission.");

    public static readonly Error NotPending = Error.Conflict(
        "Vendors.Application.NotPending",
        "Only pending applications can be reviewed.");

    public static readonly Error AlreadyApproved = Error.Conflict(
        "Vendors.Application.AlreadyApproved",
        "Application has already been approved.");

    public static readonly Error ReviewerRequired = Error.Validation(
        "Vendors.Application.ReviewerRequired",
        "Reviewer user id is required.");

    public static readonly Error StoreIdRequired = Error.Validation(
        "Vendors.Application.StoreIdRequired",
        "Approved store id is required.");

    public static readonly Error RejectionReasonRequired = Error.Validation(
        "Vendors.Application.RejectionReasonRequired",
        $"Rejection reason is required and cannot exceed {VendorApplication.MaxRejectionReasonLength} characters.");

    public static Error MissingMandatoryDocuments(IReadOnlyList<DocumentType> missingDocuments)
    {
        ArgumentNullException.ThrowIfNull(missingDocuments);

        Dictionary<string, IReadOnlyList<string>> validationErrors = missingDocuments.ToDictionary(
            static doc => doc.ToString(),
            static doc => (IReadOnlyList<string>)[$"Mandatory document '{doc}' is required."],
            StringComparer.Ordinal);

        string summary = string.Join(", ", missingDocuments.Select(static doc => doc.ToString()));
        return Error.Validation(
            "Vendors.Application.MissingMandatoryDocuments",
            $"Cannot submit application; missing mandatory documents: {summary}.",
            validationErrors);
    }
}
