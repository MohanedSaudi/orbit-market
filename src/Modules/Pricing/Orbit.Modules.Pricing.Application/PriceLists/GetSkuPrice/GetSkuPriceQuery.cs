using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;

internal sealed record GetSkuPriceQuery(Guid SkuId) : IQuery<SkuPriceDto?>;
