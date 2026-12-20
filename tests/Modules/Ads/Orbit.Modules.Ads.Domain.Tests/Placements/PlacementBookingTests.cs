using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Placements.Events;

namespace Orbit.Modules.Ads.Domain.Tests.Placements;

public sealed class PlacementBookingTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static PlacementSlot CreateHomepageSlot(TimeProvider clock) =>
        PlacementSlot.Create(
            code: "homepage_banner",
            nameEn: "Homepage Hero Banner",
            nameAr: "بانر الصفحة الرئيسية",
            dailyRate: Money.FromMajorUnits(1000m, Currency.Egp).Value,
            minDurationDays: 1,
            maxDurationDays: 30,
            timeProvider: clock).Value;

    [Fact]
    public void CreateSlot_WithNonPositiveDailyRate_ReturnsInvalidSlot()
    {
        FakeTimeProvider clock = new(BaseTime);

        Result<PlacementSlot> result = PlacementSlot.Create(
            "homepage_banner",
            "Homepage Hero Banner",
            "بانر الصفحة الرئيسية",
            Money.Zero(Currency.Egp),
            1,
            30,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(BookingErrors.InvalidSlot, result.Error);
    }

    [Fact]
    public void Book_WhenSlotAvailableForSevenDays_SucceedsCalculatesFeeAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        SlotCalendar calendar = new(slot.Id, []);
        Guid storeId = Guid.CreateVersion7();

        Result<PlacementBooking> result = PlacementBooking.Book(
            slot,
            storeId,
            period,
            "https://cdn.orbit.example/banners/promo.webp",
            calendar,
            clock);

        Assert.True(result.IsSuccess);
        PlacementBooking booking = result.Value;
        Assert.Equal(slot.Id, booking.SlotId);
        Assert.Equal(storeId, booking.StoreId);
        Assert.Equal(period, booking.Period);
        Assert.Equal(Money.FromMajorUnits(7000m, Currency.Egp).Value, booking.TotalFee);
        Assert.Equal(PlacementBookingStatus.Booked, booking.Status);

        PlacementBookedDomainEvent bookedEvent = Assert.Single(booking.DomainEvents.OfType<PlacementBookedDomainEvent>());
        Assert.Equal(booking.Id, bookedEvent.BookingId);
        Assert.Equal(slot.Id, bookedEvent.SlotId);
        Assert.Equal(booking.TotalFee, bookedEvent.TotalFee);
    }

    [Theory]
    [InlineData(1, 8)] // Exact same period
    [InlineData(0, 3)] // Overlaps start boundary
    [InlineData(6, 12)] // Overlaps end boundary
    [InlineData(3, 5)] // Contained inside existing booking
    [InlineData(0, 10)] // Encloses existing booking
    public void Book_WhenSlotAlreadyBookedForOverlappingDates_ReturnsSlotConflict(int startDayOffset, int endDayOffset)
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange existingPeriod = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking existing = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            existingPeriod,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;

        DateRange overlappingPeriod = DateRange.Create(
            BaseTime.AddDays(startDayOffset),
            BaseTime.AddDays(endDayOffset)).Value;
        SlotCalendar calendar = new(slot.Id, [existing]);

        Result<PlacementBooking> result = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            overlappingPeriod,
            null,
            calendar,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(BookingErrors.SlotConflict, result.Error);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
    }

    [Fact]
    public void Book_WhenPeriodIsAdjacentToExistingBooking_Succeeds()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange firstPeriod = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking existing = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            firstPeriod,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;

        DateRange adjacentPeriod = DateRange.Create(BaseTime.AddDays(8), BaseTime.AddDays(15)).Value;
        SlotCalendar calendar = new(slot.Id, [existing]);

        Result<PlacementBooking> result = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            adjacentPeriod,
            null,
            calendar,
            clock);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Book_WhenExistingBookingWasCancelled_AllowsRebookingSameDates()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking existing = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            period,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;

        Result cancelResult = existing.Cancel(clock);
        Assert.True(cancelResult.IsSuccess);
        Assert.Contains(existing.DomainEvents, static e => e is PlacementCancelledDomainEvent);

        SlotCalendar calendar = new(slot.Id, [existing]);
        Result<PlacementBooking> rebookResult = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            period,
            null,
            calendar,
            clock);

        Assert.True(rebookResult.IsSuccess);
    }

    [Fact]
    public void Book_WhenSlotInactiveOrPeriodInvalid_Rejects()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        SlotCalendar calendar = new(slot.Id, []);

        DateRange subDayPeriod = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(1).AddHours(12)).Value;
        Result<PlacementBooking> subDay = PlacementBooking.Book(slot, Guid.CreateVersion7(), subDayPeriod, null, calendar, clock);
        Assert.Equal(BookingErrors.InvalidDuration, subDay.Error);

        DateRange pastPeriod = DateRange.Create(BaseTime.AddDays(-2), BaseTime.AddDays(5)).Value;
        Result<PlacementBooking> past = PlacementBooking.Book(slot, Guid.CreateVersion7(), pastPeriod, null, calendar, clock);
        Assert.Equal(BookingErrors.PeriodInPast, past.Error);

        slot.Deactivate(clock);
        DateRange validPeriod = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        Result<PlacementBooking> inactive = PlacementBooking.Book(slot, Guid.CreateVersion7(), validPeriod, null, calendar, clock);
        Assert.Equal(BookingErrors.SlotInactive, inactive.Error);

        slot.Activate(clock);
        Assert.True(slot.IsActive);

        Result<PlacementBooking> emptyStore = PlacementBooking.Book(slot, Guid.Empty, validPeriod, null, calendar, clock);
        Assert.Equal(BookingErrors.InvalidStoreId, emptyStore.Error);

        SlotCalendar wrongCalendar = new(PlacementSlotId.New(clock), []);
        Result<PlacementBooking> wrongCal = PlacementBooking.Book(slot, Guid.CreateVersion7(), validPeriod, null, wrongCalendar, clock);
        Assert.Equal(BookingErrors.CalendarSlotMismatch, wrongCal.Error);
    }

    [Fact]
    public void CancelAndExpire_RejectInvalidTransitions()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            period,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;

        Assert.True(booking.Cancel(clock).IsSuccess);
        Assert.Equal(BookingErrors.AlreadyCancelled, booking.Cancel(clock).Error);

        clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(BookingErrors.AlreadyCancelled, booking.Expire(clock).Error);
    }

    [Fact]
    public void Expire_OnlySucceedsAtOrAfterPeriodEnd()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock);
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            period,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;
        booking.ClearDomainEvents();

        Result tooEarly = booking.Expire(clock);
        Assert.True(tooEarly.IsFailure);
        Assert.Equal(BookingErrors.NotYetExpired, tooEarly.Error);

        clock.Advance(TimeSpan.FromDays(8));
        Result expired = booking.Expire(clock);
        Assert.True(expired.IsSuccess);
        Assert.Equal(PlacementBookingStatus.Expired, booking.Status);
        Assert.Single(booking.DomainEvents.OfType<PlacementExpiredDomainEvent>());
    }

    [Fact]
    public void CalculateProRataRefund_BeforeStartMidPeriodAndAfterEnd_ReturnsDeterministicFloorAmounts()
    {
        FakeTimeProvider clock = new(BaseTime);
        PlacementSlot slot = CreateHomepageSlot(clock); // 1000 EGP/day => 7000 EGP for 7 days (700_000 minor units)
        DateRange period = DateRange.Create(BaseTime.AddDays(1), BaseTime.AddDays(8)).Value;
        PlacementBooking booking = PlacementBooking.Book(
            slot,
            Guid.CreateVersion7(),
            period,
            null,
            new SlotCalendar(slot.Id, []),
            clock).Value;

        // Before start => 100% refund
        Money beforeStart = booking.CalculateProRataRefund(BaseTime.AddHours(12));
        Assert.Equal(booking.TotalFee, beforeStart);

        // Exactly at start => 100% refund
        Money atStart = booking.CalculateProRataRefund(period.Start);
        Assert.Equal(booking.TotalFee, atStart);

        // 3 days elapsed, 4 days remaining => 4000 EGP
        Money afterThreeDays = booking.CalculateProRataRefund(period.Start.AddDays(3));
        Assert.Equal(Money.FromMajorUnits(4000m, Currency.Egp).Value, afterThreeDays);

        // 1/3 of a day elapsed => deterministic floor (6 + 2/3 days = 6666.666... => 666_666 minor units)
        Money afterEightHours = booking.CalculateProRataRefund(period.Start.AddHours(8));
        Assert.Equal(Money.FromMinorUnits(666_666L, Currency.Egp).Value, afterEightHours);

        // At or after end => 0 refund
        Assert.Equal(Money.Zero(Currency.Egp), booking.CalculateProRataRefund(period.End));
        Assert.Equal(Money.Zero(Currency.Egp), booking.CalculateProRataRefund(period.End.AddHours(1)));
    }
}
