using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts.Events;

internal sealed record PayoutFailedDomainEvent(
    PayoutBatchId PayoutBatchId,
    PayoutLineId PayoutLineId,
    Guid VendorId,
    BankAccountId BankAccountId,
    Money Amount,
    string FailureReason,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
