using FluentValidation;

using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Application.Applications.RejectApplication;

internal sealed class RejectApplicationCommandValidator : AbstractValidator<RejectApplicationCommand>
{
    public RejectApplicationCommandValidator()
    {
        RuleFor(x => x.ApplicationId)
            .NotEmpty()
            .WithErrorCode("Vendors.Application.IdRequired");

        RuleFor(x => x.ReviewerUserId)
            .NotEmpty()
            .WithErrorCode(ApplicationErrors.ReviewerRequired.Code);

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(VendorApplication.MaxRejectionReasonLength)
            .WithErrorCode(ApplicationErrors.RejectionReasonRequired.Code);
    }
}
