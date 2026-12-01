using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.UnpublishProduct;

internal sealed class UnpublishProductCommandValidator : AbstractValidator<UnpublishProductCommand>
{
    public UnpublishProductCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.ActorRequired");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(Product.MaxReasonLength)
            .WithErrorCode(ProductErrors.UnpublishReasonRequired.Code);
    }
}
