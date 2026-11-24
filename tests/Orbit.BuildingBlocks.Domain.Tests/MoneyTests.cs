namespace Orbit.BuildingBlocks.Domain.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("EGP", 2, 100L)]
    [InlineData("egp", 2, 100L)]
    [InlineData("SAR", 2, 100L)]
    [InlineData("AED", 2, 100L)]
    [InlineData("KWD", 3, 1000L)]
    [InlineData("BHD", 3, 1000L)]
    [InlineData("OMR", 3, 1000L)]
    [InlineData("USD", 2, 100L)]
    [InlineData("EUR", 2, 100L)]
    public void CurrencyFromCode_SupportedCodes_ReturnExpectedExponent(string code, int expectedDecimals, long expectedFactor)
    {
        Result<Currency> result = Currency.FromCode(code);

        Assert.True(result.IsSuccess);
        Assert.Equal(code.ToUpperInvariant(), result.Value.Code);
        Assert.Equal(expectedDecimals, result.Value.DecimalPlaces);
        Assert.Equal(expectedFactor, result.Value.MinorUnitFactor);
        Assert.Equal(result.Value.Code, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("XYZ")]
    public void CurrencyFromCode_UnsupportedOrBlank_ReturnsValidationError(string? code)
    {
        Result<Currency> result = Currency.FromCode(code);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void Money_EgpTwoDecimalsAndKwdThreeDecimals_RepresentExactMinorUnits()
    {
        Money egp = Money.FromMajorUnits(123.45m, Currency.Egp).Value;
        Money kwd = Money.FromMajorUnits(12.345m, Currency.Kwd).Value;

        Assert.Equal(12345L, egp.MinorUnits);
        Assert.Equal(123.45m, egp.Amount);
        Assert.Equal("123.45 EGP", egp.ToString());

        Assert.Equal(12345L, kwd.MinorUnits);
        Assert.Equal(12.345m, kwd.Amount);
        Assert.Equal("12.345 KWD", kwd.ToString());
    }

    [Fact]
    public void AddAndSubtract_MismatchedCurrencies_ReturnValidationErrorWithoutThrowing()
    {
        Money egp = Money.FromMinorUnits(1000, Currency.Egp).Value;
        Money kwd = Money.FromMinorUnits(1000, Currency.Kwd).Value;

        Result<Money> added = egp.Add(kwd);
        Result<Money> subtracted = egp.Subtract(kwd);

        Assert.True(added.IsFailure);
        Assert.Equal(ErrorType.Validation, added.Error.Type);
        Assert.Equal("Money.CurrencyMismatch", added.Error.Code);

        Assert.True(subtracted.IsFailure);
        Assert.Equal(ErrorType.Validation, subtracted.Error.Type);
        Assert.Equal("Money.CurrencyMismatch", subtracted.Error.Code);
    }

    [Fact]
    public void NegativeGuards_RejectNegativeAmountsFactorsAndUnderflow()
    {
        Result<Money> negMinor = Money.FromMinorUnits(-1, Currency.Egp);
        Result<Money> negMajor = Money.FromMajorUnits(-0.01m, Currency.Egp);
        Money ten = Money.FromMinorUnits(1000, Currency.Egp).Value;
        Money twenty = Money.FromMinorUnits(2000, Currency.Egp).Value;

        Result<Money> underflow = ten.Subtract(twenty);
        Result<Money> negFactor = ten.Multiply(-0.5m);
        Result<Money> negInt = ten.Multiply(-2);

        Assert.True(negMinor.IsFailure);
        Assert.Equal(ErrorType.Validation, negMinor.Error.Type);
        Assert.True(negMajor.IsFailure);
        Assert.Equal(ErrorType.Validation, negMajor.Error.Type);
        Assert.True(underflow.IsFailure);
        Assert.Equal(ErrorType.Validation, underflow.Error.Type);
        Assert.True(negFactor.IsFailure);
        Assert.Equal(ErrorType.Validation, negFactor.Error.Type);
        Assert.True(negInt.IsFailure);
        Assert.Equal(ErrorType.Validation, negInt.Error.Type);
    }

    [Fact]
    public void Arithmetic_SameCurrency_ComputesExpectedResults()
    {
        Money a = Money.FromMinorUnits(1050, Currency.Egp).Value;
        Money b = Money.FromMinorUnits(450, Currency.Egp).Value;
        Quantity qty = Quantity.CreatePositive(3).Value;

        Assert.Equal(1500L, a.Add(b).Value.MinorUnits);
        Assert.Equal(600L, a.Subtract(b).Value.MinorUnits);
        Assert.Equal(3150L, a.Multiply(3).Value.MinorUnits);
        Assert.Equal(3150L, a.Multiply(qty).Value.MinorUnits);
        Assert.True(Money.Zero(Currency.Kwd).IsZero);
        Assert.True(Money.Zero(Currency.Egp).Multiply(2.5m).Value.IsZero);
        Assert.True(a.Multiply(0m).Value.IsZero);
        Assert.False(a.IsZero);
    }

    [Fact]
    public void RoundingHelpers_DifferentiateBankersAndHalfUpAtMidpoints()
    {
        Money egpBankersEven = Money.FromMajorUnitsBankers(1.005m, Currency.Egp).Value;
        Money egpBankersOdd = Money.FromMajorUnitsBankers(1.015m, Currency.Egp).Value;
        Money egpHalfUpEven = Money.FromMajorUnitsHalfUp(1.005m, Currency.Egp).Value;
        Money egpHalfUpOdd = Money.FromMajorUnitsHalfUp(1.015m, Currency.Egp).Value;

        Assert.Equal(100L, egpBankersEven.MinorUnits);
        Assert.Equal(102L, egpBankersOdd.MinorUnits);
        Assert.Equal(101L, egpHalfUpEven.MinorUnits);
        Assert.Equal(102L, egpHalfUpOdd.MinorUnits);

        Money kwdBase = Money.FromMinorUnits(1, Currency.Kwd).Value;
        Assert.Equal(2L, kwdBase.MultiplyBankers(2.5m).Value.MinorUnits);
        Assert.Equal(3L, kwdBase.MultiplyHalfUp(2.5m).Value.MinorUnits);
        Assert.Equal(4L, Money.RoundBankers(3.5m));
        Assert.Equal(3L, Money.RoundHalfUp(2.5m));
    }

    [Fact]
    public void AllocateProRata_WithRoundingRemainder_SumEqualsOriginalAndRemainderGoesToLastLine()
    {
        Money total = Money.FromMinorUnits(100, Currency.Egp).Value;
        long[] equalWeights = [1, 1, 1];

        Result<IReadOnlyList<Money>> allocated = total.AllocateProRata(equalWeights);

        Assert.True(allocated.IsSuccess);
        Assert.Equal(3, allocated.Value.Count);
        Assert.Equal(33L, allocated.Value[0].MinorUnits);
        Assert.Equal(33L, allocated.Value[1].MinorUnits);
        Assert.Equal(34L, allocated.Value[2].MinorUnits);
        Assert.Equal(total.MinorUnits, allocated.Value.Sum(part => part.MinorUnits));
    }

    [Fact]
    public void AllocateProRata_WeightedLinesWithRemainder_RemainderGoesToLastPositiveLine()
    {
        Money discount = Money.FromMinorUnits(1000, Currency.Kwd).Value;
        long[] weights = [1, 2, 3];

        Result<IReadOnlyList<Money>> allocated = discount.AllocateProRata(weights);

        Assert.True(allocated.IsSuccess);
        Assert.Equal(166L, allocated.Value[0].MinorUnits);
        Assert.Equal(333L, allocated.Value[1].MinorUnits);
        Assert.Equal(501L, allocated.Value[2].MinorUnits);
        Assert.Equal(discount.MinorUnits, allocated.Value.Sum(part => part.MinorUnits));
    }

    [Fact]
    public void AllocateProRata_FromBasisMoneyAmounts_ValidatesCurrencyAndAllocates()
    {
        Money coupon = Money.FromMinorUnits(100, Currency.Egp).Value;
        Money[] matchingBasis =
        [
            Money.FromMinorUnits(1000, Currency.Egp).Value,
            Money.FromMinorUnits(2000, Currency.Egp).Value
        ];
        Money[] mismatchedBasis =
        [
            Money.FromMinorUnits(1000, Currency.Egp).Value,
            Money.FromMinorUnits(2000, Currency.Kwd).Value
        ];

        Result<IReadOnlyList<Money>> ok = coupon.AllocateProRata(matchingBasis);
        Result<IReadOnlyList<Money>> mismatch = coupon.AllocateProRata(mismatchedBasis);

        Assert.True(ok.IsSuccess);
        Assert.Equal(33L, ok.Value[0].MinorUnits);
        Assert.Equal(67L, ok.Value[1].MinorUnits);
        Assert.Equal(100L, ok.Value.Sum(p => p.MinorUnits));

        Assert.True(mismatch.IsFailure);
        Assert.Equal(ErrorType.Validation, mismatch.Error.Type);
        Assert.Equal("Money.CurrencyMismatch", mismatch.Error.Code);
    }

    [Fact]
    public void AllocateProRata_InvalidWeightsAndZeroCases_BehaveCorrectly()
    {
        Money hundred = Money.FromMinorUnits(100, Currency.Egp).Value;
        Money zero = Money.Zero(Currency.Egp);

        Assert.True(hundred.AllocateProRata(Array.Empty<long>()).IsFailure);
        Assert.True(hundred.AllocateProRata([-1L, 2L]).IsFailure);
        Assert.True(hundred.AllocateProRata([0L, 0L]).IsFailure);

        Result<IReadOnlyList<Money>> zeroAllocated = zero.AllocateProRata([0L, 0L]);
        Assert.True(zeroAllocated.IsSuccess);
        Assert.Equal(2, zeroAllocated.Value.Count);
        Assert.All(zeroAllocated.Value, part => Assert.True(part.IsZero));

        Result<IReadOnlyList<Money>> trailingZero = hundred.AllocateProRata([1L, 2L, 0L]);
        Assert.True(trailingZero.IsSuccess);
        Assert.Equal(33L, trailingZero.Value[0].MinorUnits);
        Assert.Equal(67L, trailingZero.Value[1].MinorUnits);
        Assert.Equal(0L, trailingZero.Value[2].MinorUnits);
    }

    [Fact]
    public void WorkedExample_PricingSpecSection22_MatchesExactEgpPiastres()
    {
        Money line1 = Money.FromMajorUnits(500m, Currency.Egp).Value;
        Money line2Original = Money.FromMajorUnits(500m, Currency.Egp).Value;
        Money line2AfterPromo = line2Original.Multiply(0.50m).Value;
        Money discountedSubtotal = line1.Add(line2AfterPromo).Value;

        Money coupon = discountedSubtotal.Multiply(0.10m).Value;
        Money netTotal = discountedSubtotal.Subtract(coupon).Value;

        IReadOnlyList<Money> couponParts = coupon.AllocateProRata([line1, line2AfterPromo]).Value;
        Money line1Net = line1.Subtract(couponParts[0]).Value;
        Money line2Net = line2AfterPromo.Subtract(couponParts[1]).Value;

        Money commission = netTotal.Multiply(0.10m).Value;
        Money vendorNet = netTotal.Subtract(commission).Value;

        Money line2CommissionReversal = line2Net.Multiply(0.10m).Value;
        Money vendorDebitOnReturn = line2Net.Subtract(line2CommissionReversal).Value;

        Assert.Equal(75000L, discountedSubtotal.MinorUnits);
        Assert.Equal(7500L, coupon.MinorUnits);
        Assert.Equal(67500L, netTotal.MinorUnits);
        Assert.Equal(5000L, couponParts[0].MinorUnits);
        Assert.Equal(2500L, couponParts[1].MinorUnits);
        Assert.Equal(45000L, line1Net.MinorUnits);
        Assert.Equal(22500L, line2Net.MinorUnits);
        Assert.Equal(6750L, commission.MinorUnits);
        Assert.Equal(60750L, vendorNet.MinorUnits);
        Assert.Equal(2250L, line2CommissionReversal.MinorUnits);
        Assert.Equal(20250L, vendorDebitOnReturn.MinorUnits);
    }

    [Fact]
    public void OverflowGuards_ReturnValidationErrorWithoutThrowing()
    {
        Money max = Money.FromMinorUnits(long.MaxValue, Currency.Egp).Value;
        Money one = Money.FromMinorUnits(1, Currency.Egp).Value;

        Assert.True(max.Add(one).IsFailure);
        Assert.True(max.Multiply(2).IsFailure);
        Assert.True(max.Multiply(2m).IsFailure);
        Assert.True(Money.FromMajorUnits(decimal.MaxValue, Currency.Egp).IsFailure);
    }
}
