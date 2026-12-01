using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Stores.GetStore;

internal sealed record GetStoreQuery(
    Guid StoreId,
    Guid RequestingUserId,
    bool IsAdmin) : IQuery<StoreDto>;
