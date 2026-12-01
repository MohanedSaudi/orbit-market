using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.ReinstateStore;

internal sealed record ReinstateStoreCommand(
    Guid StoreId,
    Guid AdminUserId) : ICommand;
