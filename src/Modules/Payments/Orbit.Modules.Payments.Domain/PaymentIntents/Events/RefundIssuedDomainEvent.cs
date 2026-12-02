using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents.Events;

internal sealed record RefundIssuedDomainEvent(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    Money RefundAmount,
    Money TotalRefundedAmount,
    string Reason,
    ProviderReference? RefundReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
