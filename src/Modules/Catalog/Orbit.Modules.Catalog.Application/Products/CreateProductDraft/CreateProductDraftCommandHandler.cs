using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products.CreateProductDraft;

internal sealed class CreateProductDraftCommandHandler(
    IProductRepository productRepository,
    ICategoryRepository categoryRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<CreateProductDraftCommandHandler> logger) : ICommandHandler<CreateProductDraftCommand, ProductSummaryDto>
{
    public async Task<Result<ProductSummaryDto>> HandleAsync(
        CreateProductDraftCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.create_product_draft");
        activity?.SetTag("orbit.catalog.store_id", request.StoreId);
        activity?.SetTag("orbit.catalog.category_id", request.CategoryId);

        bool isStoreActive = await vendorsApi
            .IsStoreActiveAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);
        if (!isStoreActive)
        {
            return ProductUseCaseErrors.StoreNotActive;
        }

        CategoryId categoryId = CategoryId.From(request.CategoryId);
        Category? category = await categoryRepository
            .GetByIdAsync(categoryId, cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return ProductUseCaseErrors.CategoryNotFound;
        }

        Result<LocalizedText> titleResult = LocalizedText.CreateDraft(request.TitleAr, request.TitleEn);
        if (titleResult.IsFailure)
        {
            return Result.Failure<ProductSummaryDto>(titleResult.Error);
        }

        LocalizedText? description = null;
        if (!string.IsNullOrWhiteSpace(request.DescriptionAr) || !string.IsNullOrWhiteSpace(request.DescriptionEn))
        {
            Result<LocalizedText> descResult = LocalizedText.CreateDraft(
                request.DescriptionAr,
                request.DescriptionEn,
                LocalizedText.MaxDescriptionLength);
            if (descResult.IsFailure)
            {
                return Result.Failure<ProductSummaryDto>(descResult.Error);
            }

            description = descResult.Value;
        }

        Result<Product> productResult = Product.CreateDraft(
            request.StoreId,
            categoryId,
            titleResult.Value,
            request.Slug,
            timeProvider,
            description,
            request.Brand,
            request.Attributes);
        if (productResult.IsFailure)
        {
            return Result.Failure<ProductSummaryDto>(productResult.Error);
        }

        Product product = productResult.Value;
        bool slugExists = await productRepository
            .SlugExistsForStoreAsync(request.StoreId, product.Slug, excludingId: null, cancellationToken)
            .ConfigureAwait(false);
        if (slugExists)
        {
            return ProductUseCaseErrors.SlugAlreadyExists;
        }

        if (request.Variants is not null)
        {
            foreach (ProductVariantInput variantInput in request.Variants)
            {
                Result<LocalizedText> variantTitleResult = LocalizedText.Create(variantInput.TitleAr, variantInput.TitleEn);
                if (variantTitleResult.IsFailure)
                {
                    return Result.Failure<ProductSummaryDto>(variantTitleResult.Error);
                }

                Result<Variant> addVariantResult = product.AddVariant(
                    variantInput.Sku,
                    variantTitleResult.Value,
                    variantInput.Attributes,
                    timeProvider);
                if (addVariantResult.IsFailure)
                {
                    return Result.Failure<ProductSummaryDto>(addVariantResult.Error);
                }
            }
        }

        await productRepository.AddAsync(product, cancellationToken).ConfigureAwait(false);

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "create_draft"),
            new KeyValuePair<string, object?>("outcome", "created"));
        ProductTelemetry.DraftCreated(logger, product.Id.Value, product.StoreId, request.ActorUserId);

        return Result.Success(ProductDtoMapper.ToSummaryDto(product));
    }
}
