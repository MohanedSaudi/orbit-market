namespace Orbit.Modules.Ads.Contracts.Dtos;

public sealed record PlacementSlotDto(
    Guid SlotId,
    string Code,
    string NameEn,
    string NameAr,
    long DailyRateMinorUnits,
    string CurrencyCode,
    int MinDurationDays,
    int MaxDurationDays,
    bool IsActive);

public sealed record PlacementBookingDto(
    Guid BookingId,
    Guid SlotId,
    Guid StoreId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long TotalFeeMinorUnits,
    string CurrencyCode,
    string? CreativeUrl,
    string Status);

public sealed record PlacementCalendarDto(
    IReadOnlyList<PlacementBookingDto> Bookings);
