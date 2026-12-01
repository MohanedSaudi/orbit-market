using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.UnpublishProduct;

internal sealed record UnpublishProductCommand(
    Guid ProductId,
    Guid ActorUserId,
    bool IsModeratorOrAdmin,
    string Reason) : ICommand;
