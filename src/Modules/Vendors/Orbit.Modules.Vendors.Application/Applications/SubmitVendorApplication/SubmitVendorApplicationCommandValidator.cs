using FluentValidation;

using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Application.Applications.SubmitVendorApplication;

internal sealed class SubmitVendorApplicationCommandValidator : AbstractValidator<SubmitVendorApplicationCommand>
{
    public SubmitVendorApplicationCommandValidator()
    {
        RuleFor(x => x.ApplicantUserId)
            .NotEmpty()
            .WithErrorCode(ApplicationErrors.ApplicantUserRequired.Code);

        RuleFor(x => x.BusinessName)
            .NotEmpty()
            .WithErrorCode(ApplicationErrors.BusinessNameRequired.Code)
            .MaximumLength(VendorApplication.MaxBusinessNameLength)
            .WithErrorCode(ApplicationErrors.BusinessNameTooLong.Code);

        RuleFor(x => x.BusinessNameAr)
            .MaximumLength(VendorApplication.MaxBusinessNameLength)
            .WithErrorCode(ApplicationErrors.BusinessNameTooLong.Code)
            .When(x => !string.IsNullOrWhiteSpace(x.BusinessNameAr));

        RuleForEach(x => x.Documents).ChildRules(doc =>
        {
            doc.RuleFor(d => d.DocumentType)
                .NotEmpty()
                .Must(type => Enum.TryParse<DocumentType>(type, ignoreCase: true, out _))
                .WithErrorCode(ApplicationUseCaseErrors.InvalidDocumentType.Code)
                .WithMessage("Document type is not recognized.");

            doc.RuleFor(d => d.FileName)
                .NotEmpty()
                .MaximumLength(ApplicationDocument.MaxFileNameLength)
                .WithErrorCode(ApplicationErrors.InvalidDocumentFileName.Code);

            doc.RuleFor(d => d.StorageKey)
                .NotEmpty()
                .MaximumLength(ApplicationDocument.MaxStorageKeyLength)
                .WithErrorCode(ApplicationErrors.InvalidDocumentStorageKey.Code);

            doc.RuleFor(d => d.ContentType)
                .NotEmpty()
                .MaximumLength(ApplicationDocument.MaxContentTypeLength)
                .WithErrorCode(ApplicationErrors.InvalidDocumentContentType.Code);
        });
    }
}
