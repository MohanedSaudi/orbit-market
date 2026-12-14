using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts.Events;

internal sealed record PayoutSentDomainEvent(
    PayoutBatchId PayoutBatchId,
    PayoutLineId PayoutLineId,
    Guid VendorId,
    BankAccountId BankAccountId,
    Money Amount,
    string BankTransferReference,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
