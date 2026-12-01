using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Stores.ReinstateStore;

internal sealed class ReinstateStoreCommandValidator : AbstractValidator<ReinstateStoreCommand>
{
    public ReinstateStoreCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.AdminUserId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.AdminRequired");
    }
}
