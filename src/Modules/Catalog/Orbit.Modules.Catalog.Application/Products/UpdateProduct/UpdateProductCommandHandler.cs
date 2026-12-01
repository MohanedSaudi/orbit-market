using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products.UpdateProduct;

internal sealed class UpdateProductCommandHandler(
    IProductRepository productRepository,
    ICategoryRepository categoryRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<UpdateProductCommandHandler> logger) : ICommandHandler<UpdateProductCommand>
{
    public async Task<Result> HandleAsync(
        UpdateProductCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.update_product");
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);

        Product? product = await productRepository
            .GetByIdAsync(ProductId.From(request.ProductId), cancellationToken)
            .ConfigureAwait(false);
        if (product is null)
        {
            return ProductUseCaseErrors.ProductNotFound;
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(product.StoreId, request.ActorUserId, cancellationToken)
            .ConfigureAwait(false);
        if (!isMember)
        {
            return ProductUseCaseErrors.UnauthorizedStoreAction;
        }

        bool isStoreActive = await vendorsApi
            .IsStoreActiveAsync(product.StoreId, cancellationToken)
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
            return titleResult.Error;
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
                return descResult.Error;
            }

            description = descResult.Value;
        }

        string normalizedSlug = request.Slug.Trim().ToLowerInvariant();
        bool slugExists = await productRepository
            .SlugExistsForStoreAsync(product.StoreId, normalizedSlug, excludingId: product.Id, cancellationToken)
            .ConfigureAwait(false);
        if (slugExists)
        {
            return ProductUseCaseErrors.SlugAlreadyExists;
        }

        Result updateResult = product.UpdateDetails(
            categoryId,
            titleResult.Value,
            request.Slug,
            description,
            request.Brand,
            request.Attributes,
            timeProvider);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        if (request.Variants is not null)
        {
            Result syncResult = SyncVariants(product, request.Variants, timeProvider);
            if (syncResult.IsFailure)
            {
                return syncResult.Error;
            }
        }

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "update"),
            new KeyValuePair<string, object?>("outcome", "updated"));
        ProductTelemetry.ProductUpdated(logger, product.Id.Value, product.StoreId, request.ActorUserId);

        return Result.Success();
    }

    private static Result SyncVariants(
        Product product,
        IReadOnlyList<ProductVariantUpdateInput> incoming,
        TimeProvider timeProvider)
    {
        HashSet<Guid> retainedIds = [];
        foreach (ProductVariantUpdateInput item in incoming)
        {
            Result<LocalizedText> variantTitle = LocalizedText.Create(item.TitleAr, item.TitleEn);
            if (variantTitle.IsFailure)
            {
                return variantTitle.Error;
            }

            if (item.VariantId is { } existingId && existingId != Guid.Empty)
            {
                Result updateVariant = product.UpdateVariant(
                    VariantId.From(existingId),
                    item.Sku,
                    variantTitle.Value,
                    item.Attributes,
                    timeProvider);
                if (updateVariant.IsFailure)
                {
                    return updateVariant.Error;
                }

                retainedIds.Add(existingId);
            }
            else
            {
                Result<Variant> addVariant = product.AddVariant(
                    item.Sku,
                    variantTitle.Value,
                    item.Attributes,
                    timeProvider);
                if (addVariant.IsFailure)
                {
                    return addVariant.Error;
                }

                retainedIds.Add(addVariant.Value.Id.Value);
            }
        }

        List<VariantId> toRemove =
        [
            .. product.Variants
                .Where(v => !retainedIds.Contains(v.Id.Value))
                .Select(static v => v.Id),
        ];

        foreach (VariantId variantId in toRemove)
        {
            Result removeResult = product.RemoveVariant(variantId, timeProvider);
            if (removeResult.IsFailure)
            {
                return removeResult.Error;
            }
        }

        return Result.Success();
    }
}
