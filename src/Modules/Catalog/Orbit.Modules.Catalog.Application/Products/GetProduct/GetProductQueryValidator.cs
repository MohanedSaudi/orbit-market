using FluentValidation;

namespace Orbit.Modules.Catalog.Application.Products.GetProduct;

internal sealed class GetProductQueryValidator : AbstractValidator<GetProductQuery>
{
    public GetProductQueryValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.ActorRequired");
    }
}
