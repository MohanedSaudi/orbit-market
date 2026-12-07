using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;

internal sealed record ReservePromotionBudgetsCommand(
    Guid OrderGroupId,
    Guid BuyerId,
    IReadOnlyList<PromotionBudgetLineDto> Lines) : ICommand<ReservePromotionBudgetsResultDto>;
