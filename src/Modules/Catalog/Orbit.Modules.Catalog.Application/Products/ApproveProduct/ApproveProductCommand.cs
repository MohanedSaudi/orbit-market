using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.ApproveProduct;

internal sealed record ApproveProductCommand(
    Guid ProductId,
    Guid ReviewerUserId) : ICommand;
