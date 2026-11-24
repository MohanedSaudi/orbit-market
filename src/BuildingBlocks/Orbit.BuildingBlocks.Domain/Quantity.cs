using System.Globalization;

namespace Orbit.BuildingBlocks.Domain;

public sealed record Quantity : IComparable<Quantity>
{
    public static readonly Quantity Zero = new(0);

    private Quantity(int value)
    {
        Value = value;
    }

    public int Value { get; }

    public bool IsZero => Value == 0;

    public static Result<Quantity> Create(int value) =>
        value < 0
            ? Error.Validation("Quantity.Negative", "Quantity cannot be negative.")
            : Result.Success(value == 0 ? Zero : new Quantity(value));

    public static Result<Quantity> CreatePositive(int value) =>
        value <= 0
            ? Error.Validation("Quantity.MustBePositive", "Quantity must be at least 1.")
            : Result.Success(new Quantity(value));

    public Result<Quantity> Add(Quantity other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Value > int.MaxValue - other.Value)
        {
            return Error.Validation("Quantity.Overflow", "Quantity addition exceeds supported range.");
        }

        return Result.Success(new Quantity(Value + other.Value));
    }

    public Result<Quantity> Subtract(Quantity other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Value < other.Value
            ? Error.Validation("Quantity.Negative", "Quantity cannot become negative.")
            : Create(Value - other.Value);
    }

    public int CompareTo(Quantity? other) =>
        other is null ? 1 : Value.CompareTo(other.Value);

    public static bool operator <(Quantity? left, Quantity? right) =>
        left is null ? right is not null : left.CompareTo(right) < 0;

    public static bool operator <=(Quantity? left, Quantity? right) =>
        left is null || left.CompareTo(right) <= 0;

    public static bool operator >(Quantity? left, Quantity? right) =>
        left is not null && left.CompareTo(right) > 0;

    public static bool operator >=(Quantity? left, Quantity? right) =>
        left is null ? right is null : left.CompareTo(right) >= 0;

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
