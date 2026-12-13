using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Reservations;

internal sealed record ReservationLineSpec(
    StockItemId StockItemId,
    SkuId SkuId,
    Quantity Quantity,
    FlashSaleRuleId? FlashSaleRuleId = null,
    FlashSaleBucketId? FlashSaleBucketId = null);

internal sealed class Reservation : AggregateRoot<ReservationId>
{
    public const int MaxReleaseReasonLength = 500;

    private readonly List<ReservationLine> _lines = [];

    private Reservation()
    {
    }

    private Reservation(
        ReservationId id,
        Guid orderGroupId,
        Guid buyerId,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
        : base(id)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        Status = ReservationStatus.Active;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public ReservationStatus Status { get; private set; }

    public IReadOnlyCollection<ReservationLine> Lines => _lines.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? CommittedAt { get; private set; }

    public DateTimeOffset? ReleasedAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public string? ReleaseReason { get; private set; }

    public static Result<Reservation> Create(
        Guid orderGroupId,
        Guid buyerId,
        IReadOnlyCollection<(StockItemId StockItemId, SkuId SkuId, Quantity Quantity)> lines,
        TimeProvider timeProvider,
        ReservationPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        ReservationLineSpec[] specs =
        [
            .. lines.Select(static line => new ReservationLineSpec(line.StockItemId, line.SkuId, line.Quantity)),
        ];

        return CreateFromSpecs(orderGroupId, buyerId, specs, timeProvider, policy);
    }

    public static Result<Reservation> CreateFromSpecs(
        Guid orderGroupId,
        Guid buyerId,
        IReadOnlyCollection<ReservationLineSpec> lines,
        TimeProvider timeProvider,
        ReservationPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (orderGroupId == Guid.Empty)
        {
            return ReservationErrors.InvalidOrderGroupId;
        }

        if (buyerId == Guid.Empty)
        {
            return ReservationErrors.InvalidBuyerId;
        }

        if (lines.Count == 0)
        {
            return ReservationErrors.EmptyLines;
        }

        HashSet<SkuId> seenSkus = [];
        foreach (ReservationLineSpec line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(line.StockItemId);
            ArgumentNullException.ThrowIfNull(line.SkuId);
            ArgumentNullException.ThrowIfNull(line.Quantity);

            if (line.Quantity.IsZero)
            {
                return ReservationErrors.InvalidQuantity;
            }

            if (!seenSkus.Add(line.SkuId))
            {
                return ReservationErrors.DuplicateSku;
            }
        }

        ReservationPolicy effectivePolicy = policy ?? ReservationPolicy.Default;
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset expiresAt = effectivePolicy.ComputeExpiresAt(now);

        Reservation reservation = new(
            ReservationId.New(timeProvider),
            orderGroupId,
            buyerId,
            now,
            expiresAt);

        // Sort deterministically by SkuId ASC (big-endian UUID order matching PostgreSQL ORDER BY sku_id ASC)
        // to prevent deadlocks on multi-SKU stock updates (AR-04).
        foreach (ReservationLineSpec line in lines.OrderBy(static item => item.SkuId))
        {
            reservation._lines.Add(ReservationLine.Create(
                reservation.Id,
                line.StockItemId,
                line.SkuId,
                line.Quantity,
                timeProvider,
                line.FlashSaleRuleId,
                line.FlashSaleBucketId));
        }

        reservation.RaiseDomainEvent(new StockReservedDomainEvent(
            reservation.Id,
            reservation.OrderGroupId,
            reservation.ExpiresAt,
            [.. reservation._lines.Select(l => new ReservedLineSnapshot(l.StockItemId, l.SkuId, l.Quantity.Value))],
            timeProvider));

        return Result.Success(reservation);
    }

    public bool IsExpiredAt(DateTimeOffset utcNow) =>
        Status == ReservationStatus.Expired ||
        (Status == ReservationStatus.Active && utcNow >= ExpiresAt);

    public Result Commit(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Error? statusError = ValidateActiveStatus();
        if (statusError is not null)
        {
            return statusError;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now >= ExpiresAt)
        {
            return ReservationErrors.ReservationExpired;
        }

        Status = ReservationStatus.Committed;
        CommittedAt = now;
        RaiseDomainEvent(new ReservationCommittedDomainEvent(Id, OrderGroupId, timeProvider));
        return Result.Success();
    }

    public Result Release(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Error? statusError = ValidateActiveStatus();
        if (statusError is not null)
        {
            return statusError;
        }

        string trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length is 0 or > MaxReleaseReasonLength)
        {
            return ReservationErrors.InvalidReleaseReason;
        }

        Status = ReservationStatus.Released;
        ReleasedAt = timeProvider.GetUtcNow();
        ReleaseReason = trimmedReason;
        RaiseDomainEvent(new ReservationReleasedDomainEvent(Id, OrderGroupId, trimmedReason, timeProvider));
        return Result.Success();
    }

    public Result ReleaseLines(IReadOnlyCollection<StockItemId> stockItemIds)
    {
        ArgumentNullException.ThrowIfNull(stockItemIds);

        Error? statusError = ValidateActiveStatus();
        if (statusError is not null)
        {
            return statusError;
        }

        if (stockItemIds.Count == 0)
        {
            return ReservationErrors.EmptyLines;
        }

        HashSet<StockItemId> toRemove = [.. stockItemIds];
        int removed = _lines.RemoveAll(line => toRemove.Contains(line.StockItemId));
        return removed == 0 ? ReservationErrors.EmptyLines : Result.Success();
    }

    public Result RemoveCommittedLines(IReadOnlyCollection<StockItemId> stockItemIds)
    {
        ArgumentNullException.ThrowIfNull(stockItemIds);

        if (Status != ReservationStatus.Committed)
        {
            return ValidateActiveStatus() ?? ReservationErrors.AlreadyCommitted;
        }

        if (stockItemIds.Count == 0)
        {
            return ReservationErrors.EmptyLines;
        }

        HashSet<StockItemId> toRemove = [.. stockItemIds];
        int removed = _lines.RemoveAll(line => toRemove.Contains(line.StockItemId));
        return removed == 0 ? ReservationErrors.EmptyLines : Result.Success();
    }

    public Result Expire(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Error? statusError = ValidateActiveStatus();
        if (statusError is not null)
        {
            return statusError;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now < ExpiresAt)
        {
            return ReservationErrors.NotYetExpired;
        }

        Status = ReservationStatus.Expired;
        ExpiredAt = now;
        RaiseDomainEvent(new ReservationExpiredDomainEvent(Id, OrderGroupId, timeProvider));
        return Result.Success();
    }

    private Error? ValidateActiveStatus() =>
        Status switch
        {
            ReservationStatus.Active => null,
            ReservationStatus.Committed => ReservationErrors.AlreadyCommitted,
            ReservationStatus.Released => ReservationErrors.AlreadyReleased,
            ReservationStatus.Expired => ReservationErrors.AlreadyExpired,
            _ => ReservationErrors.AlreadyExpired,
        };
}
