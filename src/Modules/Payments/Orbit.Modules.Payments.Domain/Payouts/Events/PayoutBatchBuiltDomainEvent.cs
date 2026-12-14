using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts.Events;

internal sealed record PayoutBatchBuiltDomainEvent(
    PayoutBatchId PayoutBatchId,
    string IdempotencyKey,
    Money TotalAmount,
    int LineCount,
    int SkippedCount,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
