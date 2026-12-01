using FluentValidation;

using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.InviteStaff;

internal sealed class InviteStaffCommandValidator : AbstractValidator<InviteStaffCommand>
{
    public InviteStaffCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode(StoreErrors.UnauthorizedStoreAction.Code);

        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(StoreMember.MaxEmailLength)
            .WithErrorCode(StoreErrors.MemberEmailRequired.Code);

        RuleFor(x => x.Role)
            .NotEmpty()
            .Must(static r => Enum.TryParse<StoreMemberRole>(r, ignoreCase: true, out _) && !int.TryParse(r, out _))
            .WithErrorCode(StoreUseCaseErrors.InvalidMemberRole.Code)
            .WithMessage(StoreUseCaseErrors.InvalidMemberRole.Description);
    }
}
