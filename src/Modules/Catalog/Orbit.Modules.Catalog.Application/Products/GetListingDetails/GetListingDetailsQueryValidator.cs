using FluentValidation;

namespace Orbit.Modules.Catalog.Application.Products.GetListingDetails;

internal sealed class GetListingDetailsQueryValidator : AbstractValidator<GetListingDetailsQuery>
{
    public GetListingDetailsQueryValidator()
    {
        RuleFor(x => x.ListingId)
            .NotEmpty();
    }
}
