using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record PaymentFailedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    string Reason,
    ProviderReference? ProviderReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
