using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record AdTopUpPaymentCapturedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid TopUpId,
    Guid StoreId,
    Money Amount,
    ProviderReference ProviderReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
