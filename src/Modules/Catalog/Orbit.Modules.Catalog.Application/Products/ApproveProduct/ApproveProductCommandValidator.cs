using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.ApproveProduct;

internal sealed class ApproveProductCommandValidator : AbstractValidator<ApproveProductCommand>
{
    public ApproveProductCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ReviewerUserId)
            .NotEmpty()
            .WithErrorCode(ProductErrors.ReviewerRequired.Code);
    }
}
