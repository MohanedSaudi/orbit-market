using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Applications.GetApplication;

internal sealed class GetApplicationQueryValidator : AbstractValidator<GetApplicationQuery>
{
    public GetApplicationQueryValidator()
    {
        RuleFor(x => x.ApplicationId)
            .NotEmpty()
            .WithErrorCode("Vendors.Application.IdRequired");

        RuleFor(x => x.RequestingUserId)
            .NotEmpty()
            .WithErrorCode("Vendors.Application.RequestingUserRequired");
    }
}
