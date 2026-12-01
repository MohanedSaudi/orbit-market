using FluentValidation;

namespace Orbit.Modules.Catalog.Application.Products.SubmitProduct;

internal sealed class SubmitProductCommandValidator : AbstractValidator<SubmitProductCommand>
{
    public SubmitProductCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.ActorRequired");
    }
}
