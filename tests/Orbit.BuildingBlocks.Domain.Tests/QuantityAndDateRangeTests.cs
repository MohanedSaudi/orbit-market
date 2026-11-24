namespace Orbit.BuildingBlocks.Domain.Tests;

public sealed class QuantityAndDateRangeTests
{
    [Fact]
    public void Quantity_BoundaryValues_AcceptZeroAndPositiveAndRejectInvalid()
    {
        Result<Quantity> zero = Quantity.Create(0);
        Result<Quantity> one = Quantity.CreatePositive(1);
        Result<Quantity> max = Quantity.Create(int.MaxValue);

        Result<Quantity> neg = Quantity.Create(-1);
        Result<Quantity> zeroPositive = Quantity.CreatePositive(0);
        Result<Quantity> negPositive = Quantity.CreatePositive(-5);

        Assert.True(zero.IsSuccess);
        Assert.True(zero.Value.IsZero);
        Assert.Equal(Quantity.Zero, zero.Value);
        Assert.True(one.IsSuccess);
        Assert.False(one.Value.IsZero);
        Assert.Equal(1, one.Value.Value);
        Assert.Equal("1", one.Value.ToString());
        Assert.True(max.IsSuccess);

        Assert.True(neg.IsFailure);
        Assert.Equal(ErrorType.Validation, neg.Error.Type);
        Assert.True(zeroPositive.IsFailure);
        Assert.Equal(ErrorType.Validation, zeroPositive.Error.Type);
        Assert.True(negPositive.IsFailure);
        Assert.Equal(ErrorType.Validation, negPositive.Error.Type);
    }

    [Fact]
    public void Quantity_ArithmeticAndComparison_WorkCorrectly()
    {
        Quantity two = Quantity.CreatePositive(2).Value;
        Quantity five = Quantity.CreatePositive(5).Value;
        Quantity max = Quantity.Create(int.MaxValue).Value;

        Assert.Equal(7, two.Add(five).Value.Value);
        Assert.Equal(3, five.Subtract(two).Value.Value);
        Assert.True(two.Subtract(five).IsFailure);
        Assert.True(max.Add(two).IsFailure);

        Assert.True(two < five);
        Assert.True(two <= five);
        Assert.True(five > two);
        Assert.True(five >= two);
        Assert.True(two.CompareTo(null) > 0);
    }

    [Fact]
    public void DateRange_ValidRange_NormalizesToUtcAndChecksBoundaries()
    {
        DateTimeOffset start = new(2026, 11, 24, 12, 0, 0, TimeSpan.FromHours(2));
        DateTimeOffset end = new(2026, 11, 24, 14, 0, 0, TimeSpan.FromHours(2));

        Result<DateRange> result = DateRange.Create(start, end);

        Assert.True(result.IsSuccess);
        DateRange range = result.Value;
        Assert.Equal(TimeSpan.Zero, range.Start.Offset);
        Assert.Equal(TimeSpan.Zero, range.End.Offset);
        Assert.Equal(TimeSpan.FromHours(2), range.Duration);

        Assert.False(range.Contains(start.AddTicks(-1)));
        Assert.True(range.Contains(start));
        Assert.True(range.Contains(start.AddHours(1)));
        Assert.False(range.Contains(end));
    }

    [Fact]
    public void DateRange_InvalidRanges_ReturnValidationError()
    {
        DateTimeOffset instant = new(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);

        Result<DateRange> equal = DateRange.Create(instant, instant);
        Result<DateRange> reversed = DateRange.Create(instant.AddMinutes(1), instant);

        Assert.True(equal.IsFailure);
        Assert.Equal(ErrorType.Validation, equal.Error.Type);
        Assert.Equal("DateRange.InvalidRange", equal.Error.Code);

        Assert.True(reversed.IsFailure);
        Assert.Equal(ErrorType.Validation, reversed.Error.Type);
    }

    [Fact]
    public void DateRange_IsActiveAtAndOverlaps_RespectTimeProviderAndHalfOpenSemantics()
    {
        DateTimeOffset t0 = new(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);
        DateRange first = DateRange.Create(t0, t0.AddHours(2)).Value;
        DateRange adjacent = DateRange.Create(t0.AddHours(2), t0.AddHours(4)).Value;
        DateRange overlapping = DateRange.Create(t0.AddHours(1), t0.AddHours(3)).Value;

        FixedTimeProvider inside = new(t0.AddHours(1));
        FixedTimeProvider atEnd = new(t0.AddHours(2));

        Assert.True(first.IsActiveAt(inside));
        Assert.False(first.IsActiveAt(atEnd));
        Assert.False(first.Overlaps(adjacent));
        Assert.True(first.Overlaps(overlapping));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
