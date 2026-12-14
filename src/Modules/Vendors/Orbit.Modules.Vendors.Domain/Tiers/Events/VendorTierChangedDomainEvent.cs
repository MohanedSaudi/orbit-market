using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Tiers.Events;

internal sealed record VendorTierChangedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId,
    VendorTier PreviousTier,
    VendorTier NewTier,
    decimal CommissionReductionRate) : DomainEvent(EventId, OccurredAt);
