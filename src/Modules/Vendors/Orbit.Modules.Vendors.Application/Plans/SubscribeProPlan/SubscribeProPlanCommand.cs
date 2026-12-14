using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;

internal sealed record SubscribeProPlanCommand(Guid StoreId, Guid ActorUserId) : ICommand<PlanSubscriptionDto>;
