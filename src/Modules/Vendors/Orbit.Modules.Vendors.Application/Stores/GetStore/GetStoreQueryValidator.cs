using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Stores.GetStore;

internal sealed class GetStoreQueryValidator : AbstractValidator<GetStoreQuery>
{
    public GetStoreQueryValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.RequestingUserId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.UnauthorizedStoreAction");
    }
}
