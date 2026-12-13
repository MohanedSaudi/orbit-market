using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Disputes.Events;

internal sealed record ChargebackOpenedDomainEvent(
    ChargebackId ChargebackId,
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid SubOrderId,
    Guid VendorId,
    Money DisputedAmount,
    ProviderReference ProviderDisputeReference,
    string ReasonCode,
    string Reason,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
