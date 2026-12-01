using FluentValidation;

using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Categories.CreateCategory;

internal sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator()
    {
        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Category.ActorRequired");

        RuleFor(x => x.NameAr)
            .NotEmpty()
            .MaximumLength(LocalizedText.DefaultMaxLength)
            .WithErrorCode(CategoryErrors.NameRequired.Code);

        RuleFor(x => x.NameEn)
            .NotEmpty()
            .MaximumLength(LocalizedText.DefaultMaxLength)
            .WithErrorCode(CategoryErrors.NameRequired.Code);

        RuleFor(x => x.Slug)
            .NotEmpty()
            .MaximumLength(Category.MaxSlugLength)
            .WithErrorCode(CategoryErrors.SlugRequired.Code);
    }
}
