using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts.Events;

internal sealed record PayoutBatchApprovedDomainEvent(
    PayoutBatchId PayoutBatchId,
    string IdempotencyKey,
    Guid ReviewedBy,
    Guid ApprovedBy,
    Money TotalAmount,
    int LineCount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
