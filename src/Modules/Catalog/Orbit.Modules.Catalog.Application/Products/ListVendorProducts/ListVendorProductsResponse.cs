using Orbit.Modules.Catalog.Application.Abstractions;

namespace Orbit.Modules.Catalog.Application.Products.ListVendorProducts;

internal sealed record ListVendorProductsResponse(
    IReadOnlyList<VendorProductListItem> Items,
    DateTimeOffset? NextCursorCreatedAt,
    Guid? NextCursorId,
    bool HasMore);
