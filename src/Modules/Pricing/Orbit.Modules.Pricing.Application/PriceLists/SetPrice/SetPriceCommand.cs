using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.PriceLists.SetPrice;

internal sealed record SetPriceCommand(
    Guid SkuId,
    Guid ActorUserId,
    bool IsAdmin,
    long UnitPriceMinorUnits,
    string CurrencyCode,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo) : ICommand<SkuPriceDto>;
