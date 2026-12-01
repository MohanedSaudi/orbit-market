using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.RejectProduct;

internal sealed record RejectProductCommand(
    Guid ProductId,
    Guid ReviewerUserId,
    string Reason) : ICommand;
