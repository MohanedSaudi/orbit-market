using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record PaymentAuthorizedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    Money AuthorizedAmount,
    ProviderReference ProviderReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
