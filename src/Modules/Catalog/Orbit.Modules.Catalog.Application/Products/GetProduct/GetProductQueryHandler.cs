using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products.GetProduct;

internal sealed class GetProductQueryHandler(
    IProductReadRepository productReadRepository,
    IVendorsApi vendorsApi) : IQueryHandler<GetProductQuery, GetProductResponse>
{
    public async Task<Result<GetProductResponse>> HandleAsync(
        GetProductQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ProductSummaryDto? product = await productReadRepository
            .GetByIdAsync(request.ProductId, cancellationToken)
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

        return Result.Success(new GetProductResponse(product));
    }
}
