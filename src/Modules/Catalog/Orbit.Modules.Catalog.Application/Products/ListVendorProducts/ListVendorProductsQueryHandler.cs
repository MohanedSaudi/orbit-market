using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Abstractions;

namespace Orbit.Modules.Catalog.Application.Products.ListVendorProducts;

internal sealed class ListVendorProductsQueryHandler(
    IProductReadRepository productReadRepository) : IQueryHandler<ListVendorProductsQuery, ListVendorProductsResponse>
{
    public async Task<Result<ListVendorProductsResponse>> HandleAsync(
        ListVendorProductsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<VendorProductListItem> rows = await productReadRepository
            .ListByStoreAsync(
                request.StoreId,
                request.Status,
                request.Limit + 1,
                request.CursorCreatedAt,
                request.CursorId,
                cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > request.Limit;
        IReadOnlyList<VendorProductListItem> items = hasMore ? [.. rows.Take(request.Limit)] : rows;
        VendorProductListItem? last = items.Count > 0 ? items[^1] : null;

        return Result.Success(new ListVendorProductsResponse(
            items,
            hasMore ? last?.CreatedAt : null,
            hasMore ? last?.ProductId : null,
            hasMore));
    }
}
