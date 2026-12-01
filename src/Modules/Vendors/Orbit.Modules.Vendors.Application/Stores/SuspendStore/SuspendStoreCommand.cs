using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.SuspendStore;

internal sealed record SuspendStoreCommand(
    Guid StoreId,
    Guid AdminUserId,
    string Reason) : ICommand;
