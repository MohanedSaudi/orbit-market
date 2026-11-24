namespace Orbit.BuildingBlocks.Domain;

public abstract record StronglyTypedId : IComparable<StronglyTypedId>
{
    protected StronglyTypedId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Strongly typed ID value cannot be empty.", nameof(value));
        }

        Value = value;
    }

    public Guid Value { get; }

    public static Guid NewGuid(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Guid.CreateVersion7(timeProvider.GetUtcNow());
    }

    public static Guid NewGuid() => NewGuid(TimeProvider.System);

    public int CompareTo(StronglyTypedId? other)
    {
        if (other is null)
        {
            return 1;
        }

        if (other.GetType() != GetType())
        {
            throw new ArgumentException(
                $"Cannot compare '{GetType().Name}' with '{other.GetType().Name}'.",
                nameof(other));
        }

        Span<byte> left = stackalloc byte[16];
        Span<byte> right = stackalloc byte[16];
        Value.TryWriteBytes(left, bigEndian: true, out _);
        other.Value.TryWriteBytes(right, bigEndian: true, out _);
        return left.SequenceCompareTo(right);
    }

    public static bool operator <(StronglyTypedId? left, StronglyTypedId? right) =>
        left is null ? right is not null : left.CompareTo(right) < 0;

    public static bool operator <=(StronglyTypedId? left, StronglyTypedId? right) =>
        left is null || left.CompareTo(right) <= 0;

    public static bool operator >(StronglyTypedId? left, StronglyTypedId? right) =>
        left is not null && left.CompareTo(right) > 0;

    public static bool operator >=(StronglyTypedId? left, StronglyTypedId? right) =>
        left is null ? right is null : left.CompareTo(right) >= 0;

    public sealed override string ToString() => Value.ToString();
}
