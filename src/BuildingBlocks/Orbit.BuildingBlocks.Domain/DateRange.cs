namespace Orbit.BuildingBlocks.Domain;

public sealed record DateRange
{
    private DateRange(DateTimeOffset start, DateTimeOffset end)
    {
        Start = start;
        End = end;
    }

    public DateTimeOffset Start { get; }

    public DateTimeOffset End { get; }

    public TimeSpan Duration => End - Start;

    public static Result<DateRange> Create(DateTimeOffset start, DateTimeOffset end)
    {
        DateTimeOffset utcStart = start.ToUniversalTime();
        DateTimeOffset utcEnd = end.ToUniversalTime();

        return utcStart >= utcEnd
            ? Error.Validation("DateRange.InvalidRange", "Start date must be strictly before end date.")
            : Result.Success(new DateRange(utcStart, utcEnd));
    }

    public bool Contains(DateTimeOffset instant)
    {
        DateTimeOffset utcInstant = instant.ToUniversalTime();
        return utcInstant >= Start && utcInstant < End;
    }

    public bool IsActiveAt(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Contains(timeProvider.GetUtcNow());
    }

    public bool Overlaps(DateRange other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Start < other.End && other.Start < End;
    }
}
