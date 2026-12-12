using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;

internal sealed record GetFlashSaleQuery(Guid SkuId) : IQuery<FlashSaleRuleDto>;
