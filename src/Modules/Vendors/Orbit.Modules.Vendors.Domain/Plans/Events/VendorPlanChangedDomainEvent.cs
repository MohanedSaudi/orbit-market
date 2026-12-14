using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Plans.Events;

internal sealed record VendorPlanChangedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId,
    SubscriptionPlan PreviousPlan,
    SubscriptionPlan NewPlan,
    decimal CommissionReductionRate) : DomainEvent(EventId, OccurredAt);
