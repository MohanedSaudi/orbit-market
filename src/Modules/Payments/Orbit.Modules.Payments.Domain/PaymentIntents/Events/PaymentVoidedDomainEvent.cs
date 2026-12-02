using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record PaymentVoidedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    string Reason,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
