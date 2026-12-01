using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products.UnpublishProduct;

internal sealed class UnpublishProductCommandHandler(
    IProductRepository productRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<UnpublishProductCommandHandler> logger) : ICommandHandler<UnpublishProductCommand>
{
    public async Task<Result> HandleAsync(
        UnpublishProductCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.unpublish_product");
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);

        Product? product = await productRepository
            .GetByIdAsync(ProductId.From(request.ProductId), cancellationToken)
            .ConfigureAwait(false);
        if (product is null)
        {
            return ProductUseCaseErrors.ProductNotFound;
        }

        if (!request.IsModeratorOrAdmin)
        {
            bool isMember = await vendorsApi
                .IsStoreMemberAsync(product.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (!isMember)
            {
                return ProductUseCaseErrors.UnauthorizedStoreAction;
            }
        }

        Result unpublishResult = product.Unpublish(request.Reason, timeProvider);
        if (unpublishResult.IsFailure)
        {
            return unpublishResult.Error;
        }

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "unpublish"),
            new KeyValuePair<string, object?>("outcome", "unpublished"));
        ProductTelemetry.ProductUnpublished(logger, product.Id.Value, product.StoreId, request.ActorUserId);

        return Result.Success();
    }
}
