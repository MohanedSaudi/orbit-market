using FluentValidation;

using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Application.Applications.ApproveApplication;

internal sealed class ApproveApplicationCommandValidator : AbstractValidator<ApproveApplicationCommand>
{
    public ApproveApplicationCommandValidator()
    {
        RuleFor(x => x.ApplicationId)
            .NotEmpty()
            .WithErrorCode("Vendors.Application.IdRequired");

        RuleFor(x => x.ReviewerUserId)
            .NotEmpty()
            .WithErrorCode(ApplicationErrors.ReviewerRequired.Code);
    }
}
