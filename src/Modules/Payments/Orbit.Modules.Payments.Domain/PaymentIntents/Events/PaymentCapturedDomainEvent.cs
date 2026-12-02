using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record PaymentCapturedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    Money CapturedAmount,
    Money TotalCapturedAmount,
    ProviderReference ProviderReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
