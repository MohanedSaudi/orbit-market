using FluentValidation;

using Orbit.Modules.Catalog.Domain.Categories;

namespace Orbit.Modules.Catalog.Application.Categories.UpdateAttributeTemplate;

internal sealed class UpdateAttributeTemplateCommandValidator : AbstractValidator<UpdateAttributeTemplateCommand>
{
    public UpdateAttributeTemplateCommandValidator()
    {
        RuleFor(x => x.CategoryId)
            .NotEmpty()
            .WithErrorCode("Catalog.Category.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Category.ActorRequired");

        RuleFor(x => x.Definitions)
            .NotNull()
            .WithErrorCode(CategoryErrors.AttributeTemplateRequired.Code);
    }
}
