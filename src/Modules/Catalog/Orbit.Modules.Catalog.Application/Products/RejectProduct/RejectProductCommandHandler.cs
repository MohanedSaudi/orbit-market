using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.RejectProduct;

internal sealed class RejectProductCommandHandler(
    IProductRepository productRepository,
    TimeProvider timeProvider,
    ILogger<RejectProductCommandHandler> logger) : ICommandHandler<RejectProductCommand>
{
    public async Task<Result> HandleAsync(
        RejectProductCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.reject_product");
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);
        activity?.SetTag("orbit.catalog.reviewer_user_id", request.ReviewerUserId);

        Product? product = await productRepository
            .GetByIdAsync(ProductId.From(request.ProductId), cancellationToken)
            .ConfigureAwait(false);
        if (product is null)
        {
            return ProductUseCaseErrors.ProductNotFound;
        }

        Result rejectResult = product.Reject(request.ReviewerUserId, request.Reason, timeProvider);
        if (rejectResult.IsFailure)
        {
            return rejectResult.Error;
        }

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "reject"),
            new KeyValuePair<string, object?>("outcome", "rejected"));
        ProductTelemetry.ProductRejected(logger, product.Id.Value, product.StoreId, request.ReviewerUserId);

        return Result.Success();
    }
}
