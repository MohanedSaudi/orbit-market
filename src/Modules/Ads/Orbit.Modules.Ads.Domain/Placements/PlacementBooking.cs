using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Placements.Events;

namespace Orbit.Modules.Ads.Domain.Placements;

internal enum PlacementBookingStatus
{
    Booked = 1,
    Active = 2,
    Expired = 3,
    Cancelled = 4,
}

internal sealed class PlacementBooking : AggregateRoot<PlacementBookingId>
{
    public const int MaxCreativeUrlLength = 512;

    private PlacementBooking(
        PlacementBookingId id,
        PlacementSlotId slotId,
        Guid storeId,
        DateRange period,
        Money totalFee,
        string? creativeUrl,
        DateTimeOffset now)
        : base(id)
    {
        SlotId = slotId;
        StoreId = storeId;
        Period = period;
        TotalFee = totalFee;
        CreativeUrl = creativeUrl;
        Status = PlacementBookingStatus.Booked;
        CreatedAt = now;
        UpdatedAt = now;
    }

    private PlacementBooking()
    {
        SlotId = null!;
        Period = null!;
        TotalFee = null!;
    }

    public PlacementSlotId SlotId { get; private init; }

    public Guid StoreId { get; private init; }

    public DateRange Period { get; private init; }

    public Money TotalFee { get; private init; }

    public string? CreativeUrl { get; private set; }

    public PlacementBookingStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public static Result<PlacementBooking> Book(
        PlacementSlot slot,
        Guid storeId,
        DateRange period,
        string? creativeUrl,
        SlotCalendar calendar,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return BookingErrors.InvalidStoreId;
        }

        if (!slot.IsActive)
        {
            return BookingErrors.SlotInactive;
        }

        if (calendar.SlotId != slot.Id)
        {
            return BookingErrors.CalendarSlotMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (period.Start < now)
        {
            return BookingErrors.PeriodInPast;
        }

        string? normalizedCreativeUrl = string.IsNullOrWhiteSpace(creativeUrl)
            ? null
            : creativeUrl.Trim();
        if (normalizedCreativeUrl is not null && normalizedCreativeUrl.Length > MaxCreativeUrlLength)
        {
            return BookingErrors.InvalidCreativeUrl;
        }

        Result availability = calendar.EnsureAvailable(period);
        if (availability.IsFailure)
        {
            return availability.Error;
        }

        Result<Money> feeResult = slot.CalculateFee(period);
        if (feeResult.IsFailure)
        {
            return feeResult.Error;
        }

        PlacementBooking booking = new(
            PlacementBookingId.New(timeProvider),
            slot.Id,
            storeId,
            period,
            feeResult.Value,
            normalizedCreativeUrl,
            now);

        booking.RaiseDomainEvent(new PlacementBookedDomainEvent(
            booking.Id,
            booking.SlotId,
            booking.StoreId,
            booking.Period.Start,
            booking.Period.End,
            booking.TotalFee,
            timeProvider));

        return Result.Success(booking);
    }

    public Result Cancel(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == PlacementBookingStatus.Cancelled)
        {
            return BookingErrors.AlreadyCancelled;
        }

        if (Status == PlacementBookingStatus.Expired)
        {
            return BookingErrors.AlreadyExpired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PlacementBookingStatus.Cancelled;
        CancelledAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PlacementCancelledDomainEvent(Id, SlotId, StoreId, timeProvider));
        return Result.Success();
    }

    public Result Expire(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == PlacementBookingStatus.Cancelled)
        {
            return BookingErrors.AlreadyCancelled;
        }

        if (Status == PlacementBookingStatus.Expired)
        {
            return BookingErrors.AlreadyExpired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now < Period.End)
        {
            return BookingErrors.NotYetExpired;
        }

        Status = PlacementBookingStatus.Expired;
        ExpiredAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PlacementExpiredDomainEvent(Id, SlotId, StoreId, timeProvider));
        return Result.Success();
    }

    public Money CalculateProRataRefund(DateTimeOffset asOfUtc)
    {
        if (asOfUtc <= Period.Start)
        {
            return TotalFee;
        }

        if (asOfUtc >= Period.End)
        {
            return Money.Zero(TotalFee.Currency);
        }

        long totalTicks = Period.Duration.Ticks;
        long remainingTicks = (Period.End - asOfUtc).Ticks;
        long refundMinorUnits = (long)((Int128)TotalFee.MinorUnits * remainingTicks / totalTicks);
        return refundMinorUnits <= 0
            ? Money.Zero(TotalFee.Currency)
            : Money.FromMinorUnits(refundMinorUnits, TotalFee.Currency).Value;
    }
}
