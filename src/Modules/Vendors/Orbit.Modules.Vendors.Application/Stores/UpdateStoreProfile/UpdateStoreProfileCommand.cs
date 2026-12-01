using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.UpdateStoreProfile;

internal sealed record UpdateStoreProfileCommand(
    Guid StoreId,
    Guid ActorUserId,
    string Name,
    string? NameAr,
    string? ReturnPolicy,
    string? ShippingPolicy,
    string? SupportEmail,
    string? SupportPhone) : ICommand;
