using FluentValidation;

using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.RemoveStaff;

internal sealed class RemoveStaffCommandValidator : AbstractValidator<RemoveStaffCommand>
{
    public RemoveStaffCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.MemberId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.MemberIdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode(StoreErrors.UnauthorizedStoreAction.Code);
    }
}
