using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.RejectProduct;

internal sealed class RejectProductCommandValidator : AbstractValidator<RejectProductCommand>
{
    public RejectProductCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.IdRequired");

        RuleFor(x => x.ReviewerUserId)
            .NotEmpty()
            .WithErrorCode(ProductErrors.ReviewerRequired.Code);

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(Product.MaxReasonLength)
            .WithErrorCode(ProductErrors.RejectionReasonRequired.Code);
    }
}
