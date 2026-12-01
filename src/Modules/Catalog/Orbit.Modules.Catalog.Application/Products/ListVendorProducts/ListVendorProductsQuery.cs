using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.ListVendorProducts;

internal sealed record ListVendorProductsQuery(
    Guid StoreId,
    Guid ActorUserId,
    bool IsModeratorOrAdmin,
    string? Status,
    int Limit = 20,
    DateTimeOffset? CursorCreatedAt = null,
    Guid? CursorId = null) : IQuery<ListVendorProductsResponse>;
