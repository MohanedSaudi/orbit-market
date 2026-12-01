using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.CreateProductDraft;

internal sealed class CreateProductDraftCommandValidator : AbstractValidator<CreateProductDraftCommand>
{
    public CreateProductDraftCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode(ProductErrors.StoreRequired.Code);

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

        RuleFor(x => x.TitleAr)
            .MaximumLength(LocalizedText.DefaultMaxLength)
            .When(x => x.TitleAr is not null);

        RuleFor(x => x.TitleEn)
            .MaximumLength(LocalizedText.DefaultMaxLength)
            .When(x => x.TitleEn is not null);

        RuleFor(x => x.Brand)
            .MaximumLength(Product.MaxBrandLength)
            .When(x => x.Brand is not null)
            .WithErrorCode(ProductErrors.BrandTooLong.Code);
    }
}
