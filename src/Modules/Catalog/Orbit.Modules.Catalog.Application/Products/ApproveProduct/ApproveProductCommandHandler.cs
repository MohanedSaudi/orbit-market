using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.ApproveProduct;

internal sealed class ApproveProductCommandHandler(
    IProductRepository productRepository,
    TimeProvider timeProvider,
    ILogger<ApproveProductCommandHandler> logger) : ICommandHandler<ApproveProductCommand>
{
    public async Task<Result> HandleAsync(
        ApproveProductCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.approve_product");
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);
        activity?.SetTag("orbit.catalog.reviewer_user_id", request.ReviewerUserId);

        Product? product = await productRepository
            .GetByIdAsync(ProductId.From(request.ProductId), cancellationToken)
            .ConfigureAwait(false);
        if (product is null)
        {
            return ProductUseCaseErrors.ProductNotFound;
        }

        Result approveResult = product.Approve(request.ReviewerUserId, timeProvider);
        if (approveResult.IsFailure)
        {
            return approveResult.Error;
        }

        ProductTelemetry.ProductActions.Add(
            1,
            new KeyValuePair<string, object?>("action", "approve"),
            new KeyValuePair<string, object?>("outcome", "published"));
        ProductTelemetry.ProductApproved(logger, product.Id.Value, product.StoreId, request.ReviewerUserId);

        return Result.Success();
    }
}
