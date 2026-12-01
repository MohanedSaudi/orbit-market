using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.UpdateProduct;

internal sealed class UpdateProductCommandValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.ActorRequired");

        RuleFor(x => x.CategoryId)
            .NotEmpty()
            .WithErrorCode(ProductErrors.CategoryRequired.Code);

        RuleFor(x => x.Slug)
            .NotEmpty()
            .MaximumLength(Product.MaxSlugLength)
            .WithErrorCode(ProductErrors.SlugRequired.Code);

        RuleFor(x => x.Brand)
            .MaximumLength(Product.MaxBrandLength)
            .When(x => x.Brand is not null)
            .WithErrorCode(ProductErrors.BrandTooLong.Code);
    }
}
