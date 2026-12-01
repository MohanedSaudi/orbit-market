using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.GetProduct;

internal sealed record GetProductQuery(
    Guid ProductId,
    Guid ActorUserId,
    bool IsModeratorOrAdmin) : IQuery<GetProductResponse>;
