using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.SubmitProduct;

internal sealed record SubmitProductCommand(
    Guid ProductId,
    Guid ActorUserId) : ICommand;
