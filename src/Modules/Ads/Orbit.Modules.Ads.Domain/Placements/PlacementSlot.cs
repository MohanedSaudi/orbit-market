using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements;

internal sealed class PlacementSlot : AggregateRoot<PlacementSlotId>
{
    public const int MaxCodeLength = 64;
    public const int MaxNameLength = 120;

    private PlacementSlot(
        PlacementSlotId id,
        string code,
        string nameEn,
        string nameAr,
        Money dailyRate,
        int minDurationDays,
        int maxDurationDays,
        DateTimeOffset now)
        : base(id)
    {
        Code = code;
        NameEn = nameEn;
        NameAr = nameAr;
        DailyRate = dailyRate;
        MinDurationDays = minDurationDays;
        MaxDurationDays = maxDurationDays;
        IsActive = true;
        CreatedAt = now;
        UpdatedAt = now;
    }

    private PlacementSlot()
    {
        Code = string.Empty;
        NameEn = string.Empty;
        NameAr = string.Empty;
        DailyRate = null!;
    }

    public string Code { get; private init; }

    public string NameEn { get; private set; }

    public string NameAr { get; private set; }

    public Money DailyRate { get; private set; }

    public int MinDurationDays { get; private set; }

    public int MaxDurationDays { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<PlacementSlot> Create(
        string code,
        string nameEn,
        string nameAr,
        Money dailyRate,
        int minDurationDays,
        int maxDurationDays,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dailyRate);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedCode = (code ?? string.Empty).Trim().ToLowerInvariant();
        string trimmedEn = (nameEn ?? string.Empty).Trim();
        string trimmedAr = (nameAr ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(normalizedCode)
            || normalizedCode.Length > MaxCodeLength
            || string.IsNullOrWhiteSpace(trimmedEn)
            || trimmedEn.Length > MaxNameLength
            || string.IsNullOrWhiteSpace(trimmedAr)
            || trimmedAr.Length > MaxNameLength
            || dailyRate.MinorUnits <= 0
            || minDurationDays < 1
            || maxDurationDays < minDurationDays)
        {
            return BookingErrors.InvalidSlot;
        }

        return Result.Success(new PlacementSlot(
            PlacementSlotId.New(timeProvider),
            normalizedCode,
            trimmedEn,
            trimmedAr,
            dailyRate,
            minDurationDays,
            maxDurationDays,
            timeProvider.GetUtcNow()));
    }

    public Result<Money> CalculateFee(DateRange period)
    {
        ArgumentNullException.ThrowIfNull(period);

        long durationTicks = period.Duration.Ticks;
        if (durationTicks <= 0 || durationTicks % TimeSpan.TicksPerDay != 0)
        {
            return BookingErrors.InvalidDuration;
        }

        long daysLong = durationTicks / TimeSpan.TicksPerDay;
        if (daysLong < MinDurationDays || daysLong > MaxDurationDays || daysLong > int.MaxValue)
        {
            return BookingErrors.InvalidDuration;
        }

        return DailyRate.Multiply((int)daysLong);
    }

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }
}
