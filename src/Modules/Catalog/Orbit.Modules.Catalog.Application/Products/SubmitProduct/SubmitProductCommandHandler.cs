using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products.SubmitProduct;

internal sealed class SubmitProductCommandHandler(
    IProductRepository productRepository,
    ICategoryRepository categoryRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<SubmitProductCommandHandler> logger) : ICommandHandler<SubmitProductCommand>
{
    public async Task<Result> HandleAsync(
        SubmitProductCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.submit_product");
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

        Category? category = await categoryRepository
            .GetByIdAsync(product.CategoryId, cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return ProductUseCaseErrors.CategoryNotFound;
        }

        Result submitResult = product.Submit(category, timeProvider);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "submit"),
            new KeyValuePair<string, object?>("outcome", "submitted"));
        ProductTelemetry.ProductSubmitted(logger, product.Id.Value, product.StoreId, request.ActorUserId);

        return Result.Success();
    }
}
