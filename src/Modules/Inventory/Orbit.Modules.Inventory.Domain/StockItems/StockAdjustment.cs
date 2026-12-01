using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems;

internal sealed class StockAdjustment : Entity<StockAdjustmentId>
{
    public const int MaxReferenceLength = 200;

    private StockAdjustment()
    {
        StockItemId = null!;
    }

    private StockAdjustment(
        StockAdjustmentId id,
        StockItemId stockItemId,
        int delta,
        int onHandBefore,
        int onHandAfter,
        AdjustmentReason reason,
        string? reference,
        Guid? actorUserId,
        DateTimeOffset occurredAt)
        : base(id)
    {
        StockItemId = stockItemId;
        Delta = delta;
        OnHandBefore = onHandBefore;
        OnHandAfter = onHandAfter;
        Reason = reason;
        Reference = reference;
        ActorUserId = actorUserId;
        OccurredAt = occurredAt;
    }

    public StockItemId StockItemId { get; private set; }

    public int Delta { get; private set; }

    public int OnHandBefore { get; private set; }

    public int OnHandAfter { get; private set; }

    public AdjustmentReason Reason { get; private set; }

    public string? Reference { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    internal static StockAdjustment Record(
        StockItemId stockItemId,
        int delta,
        int onHandBefore,
        int onHandAfter,
        AdjustmentReason reason,
        string? reference,
        Guid? actorUserId,
        TimeProvider timeProvider)
    {
        string? normalizedRef = string.IsNullOrWhiteSpace(reference)
            ? null
            : reference.Trim()[..Math.Min(reference.Trim().Length, MaxReferenceLength)];

        return new StockAdjustment(
            StockAdjustmentId.New(timeProvider),
            stockItemId,
            delta,
            onHandBefore,
            onHandAfter,
            reason,
            normalizedRef,
            actorUserId,
            timeProvider.GetUtcNow());
    }
}
