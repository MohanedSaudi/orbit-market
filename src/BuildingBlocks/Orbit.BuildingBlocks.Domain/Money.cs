using System.Globalization;

namespace Orbit.BuildingBlocks.Domain;

public sealed record Money
{
    private Money(long minorUnits, Currency currency)
    {
        MinorUnits = minorUnits;
        Currency = currency;
    }

    public long MinorUnits { get; }

    public Currency Currency { get; }

    public decimal Amount => MinorUnits / (decimal)Currency.MinorUnitFactor;

    public bool IsZero => MinorUnits == 0;

    public static Money Zero(Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return new Money(0, currency);
    }

    public static Result<Money> FromMinorUnits(long minorUnits, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        if (minorUnits < 0)
        {
            return Error.Validation("Money.NegativeAmount", "Money amount cannot be negative.");
        }

        return Result.Success(new Money(minorUnits, currency));
    }

    public static Result<Money> FromMajorUnits(
        decimal amount,
        Currency currency,
        MidpointRounding rounding = MidpointRounding.ToEven)
    {
        ArgumentNullException.ThrowIfNull(currency);

        if (amount < 0)
        {
            return Error.Validation("Money.NegativeAmount", "Money amount cannot be negative.");
        }

        decimal maxMajor = (decimal)long.MaxValue / currency.MinorUnitFactor;
        if (amount > maxMajor)
        {
            return Error.Validation("Money.Overflow", "Money amount exceeds supported range.");
        }

        decimal rounded = Math.Round(amount * currency.MinorUnitFactor, 0, rounding);
        if (rounded > long.MaxValue)
        {
            return Error.Validation("Money.Overflow", "Money amount exceeds supported range.");
        }

        return Result.Success(new Money((long)rounded, currency));
    }

    public static Result<Money> FromMajorUnitsBankers(decimal amount, Currency currency) =>
        FromMajorUnits(amount, currency, MidpointRounding.ToEven);

    public static Result<Money> FromMajorUnitsHalfUp(decimal amount, Currency currency) =>
        FromMajorUnits(amount, currency, MidpointRounding.AwayFromZero);

    public static long RoundBankers(decimal value) =>
        (long)Math.Round(value, 0, MidpointRounding.ToEven);

    public static long RoundHalfUp(decimal value) =>
        (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);

    public Result<Money> Add(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Currency != other.Currency)
        {
            return CurrencyMismatchError(other.Currency);
        }

        if (MinorUnits > long.MaxValue - other.MinorUnits)
        {
            return Error.Validation("Money.Overflow", "Money addition exceeds supported range.");
        }

        return Result.Success(new Money(MinorUnits + other.MinorUnits, Currency));
    }

    public Result<Money> Subtract(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Currency != other.Currency)
        {
            return CurrencyMismatchError(other.Currency);
        }

        if (MinorUnits < other.MinorUnits)
        {
            return Error.Validation("Money.NegativeAmount", "Subtraction cannot produce a negative amount.");
        }

        return Result.Success(new Money(MinorUnits - other.MinorUnits, Currency));
    }

    public Result<Money> Multiply(int multiplier)
    {
        if (multiplier < 0)
        {
            return Error.Validation("Money.NegativeFactor", "Multiplier cannot be negative.");
        }

        if (multiplier > 0 && MinorUnits > long.MaxValue / multiplier)
        {
            return Error.Validation("Money.Overflow", "Money multiplication exceeds supported range.");
        }

        return Result.Success(new Money(MinorUnits * multiplier, Currency));
    }

    public Result<Money> Multiply(Quantity quantity)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        return Multiply(quantity.Value);
    }

    public Result<Money> Multiply(decimal factor, MidpointRounding rounding = MidpointRounding.ToEven)
    {
        if (factor < 0)
        {
            return Error.Validation("Money.NegativeFactor", "Multiplier cannot be negative.");
        }

        if (MinorUnits == 0 || factor == 0)
        {
            return Result.Success(Zero(Currency));
        }

        if (factor > (decimal)long.MaxValue / MinorUnits)
        {
            return Error.Validation("Money.Overflow", "Money multiplication exceeds supported range.");
        }

        decimal rounded = Math.Round(MinorUnits * factor, 0, rounding);
        if (rounded > long.MaxValue)
        {
            return Error.Validation("Money.Overflow", "Money multiplication exceeds supported range.");
        }

        return Result.Success(new Money((long)rounded, Currency));
    }

    public Result<Money> MultiplyBankers(decimal factor) => Multiply(factor, MidpointRounding.ToEven);

    public Result<Money> MultiplyHalfUp(decimal factor) => Multiply(factor, MidpointRounding.AwayFromZero);

    public Result<IReadOnlyList<Money>> AllocateProRata(IReadOnlyList<long> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);

        if (weights.Count == 0)
        {
            return Error.Validation("Money.EmptyAllocationWeights", "At least one allocation weight is required.");
        }

        Int128 totalWeight = 0;
        int lastPositiveIndex = -1;

        for (int i = 0; i < weights.Count; i++)
        {
            long weight = weights[i];
            if (weight < 0)
            {
                return Error.Validation("Money.NegativeAllocationWeight", "Allocation weights cannot be negative.");
            }

            if (weight > 0)
            {
                totalWeight += weight;
                lastPositiveIndex = i;
            }
        }

        if (totalWeight == 0)
        {
            if (MinorUnits == 0)
            {
                Money[] zeros = new Money[weights.Count];
                Array.Fill(zeros, Zero(Currency));
                return Result.Success<IReadOnlyList<Money>>(zeros);
            }

            return Error.Validation("Money.ZeroTotalWeight", "Cannot allocate a non-zero amount across zero total weight.");
        }

        Money[] parts = new Money[weights.Count];
        long allocated = 0;

        for (int i = 0; i < weights.Count; i++)
        {
            long share = (long)((Int128)MinorUnits * weights[i] / totalWeight);
            parts[i] = new Money(share, Currency);
            allocated += share;
        }

        long remainder = MinorUnits - allocated;
        if (remainder > 0)
        {
            parts[lastPositiveIndex] = new Money(parts[lastPositiveIndex].MinorUnits + remainder, Currency);
        }

        return Result.Success<IReadOnlyList<Money>>(parts);
    }

    public Result<IReadOnlyList<Money>> AllocateProRata(IReadOnlyList<Money> basisAmounts)
    {
        ArgumentNullException.ThrowIfNull(basisAmounts);

        long[] weights = new long[basisAmounts.Count];
        for (int i = 0; i < basisAmounts.Count; i++)
        {
            Money basis = basisAmounts[i];
            ArgumentNullException.ThrowIfNull(basis);

            if (basis.Currency != Currency)
            {
                return CurrencyMismatchError(basis.Currency);
            }

            weights[i] = basis.MinorUnits;
        }

        return AllocateProRata(weights);
    }

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Amount.ToString($"F{Currency.DecimalPlaces}", CultureInfo.InvariantCulture)} {Currency.Code}");

    private Error CurrencyMismatchError(Currency other) =>
        Error.Validation(
            "Money.CurrencyMismatch",
            $"Cannot operate on mismatched currencies '{Currency.Code}' and '{other.Code}'.");
}
