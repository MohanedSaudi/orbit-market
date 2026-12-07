using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Engine.PriceCart;

internal sealed record PriceCartCommand(
    Guid? CartId,
    Guid? BuyerId,
    IReadOnlyList<PriceCartLineRequestDto> Lines,
    string? GovernorateCode = null,
    string? CouponCode = null) : ICommand<PriceSnapshotDto>;
