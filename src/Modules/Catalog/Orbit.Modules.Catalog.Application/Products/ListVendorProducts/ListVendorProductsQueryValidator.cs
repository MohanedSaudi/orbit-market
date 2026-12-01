using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.ListVendorProducts;

internal sealed class ListVendorProductsQueryValidator : AbstractValidator<ListVendorProductsQuery>
{
    public const int MaxPageSize = 100;

    public ListVendorProductsQueryValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode(ProductErrors.StoreRequired.Code);

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode("Catalog.Product.ActorRequired");

        RuleFor(x => x.Limit)
            .InclusiveBetween(1, MaxPageSize)
            .WithErrorCode("Catalog.Product.InvalidPageSize");

        RuleFor(x => x.Status)
            .Must(status => Enum.TryParse<ProductStatus>(status, ignoreCase: true, out ProductStatus parsed) && Enum.IsDefined(parsed))
            .When(x => !string.IsNullOrWhiteSpace(x.Status))
            .WithErrorCode("Catalog.Product.InvalidStatusFilter");

        RuleFor(x => x)
            .Must(x => x.CursorCreatedAt.HasValue == x.CursorId.HasValue)
            .WithErrorCode("Catalog.Product.InvalidCursor")
            .WithMessage("Both cursorCreatedAt and cursorId must be provided together.");
    }
}
