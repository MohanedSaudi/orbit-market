using FluentValidation;

using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.AcceptInvitation;

internal sealed class AcceptInvitationCommandValidator : AbstractValidator<AcceptInvitationCommand>
{
    public AcceptInvitationCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.MemberId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.MemberIdRequired");

        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode(StoreErrors.OwnerUserRequired.Code);
    }
}
