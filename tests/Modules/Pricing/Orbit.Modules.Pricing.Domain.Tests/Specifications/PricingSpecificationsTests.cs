using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Tests.Specifications;

public sealed class PricingSpecificationsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DateWindowSpecification_EvaluatesHalfOpenUtcRange()
    {
        DateRange window = DateRange.Create(BaseTime, BaseTime.AddHours(2)).Value;
        DateWindowSpecification spec = DateWindowSpecification.Create(window).Value;

        Assert.True(spec.IsSatisfiedBy(CreateContext(evaluatedAt: BaseTime)));
        Assert.True(spec.IsSatisfiedBy(CreateContext(evaluatedAt: BaseTime.AddHours(1))));

        Result before = spec.Evaluate(CreateContext(evaluatedAt: BaseTime.AddSeconds(-1)));
        Assert.True(before.IsFailure);
        Assert.Equal(SpecificationErrors.OutsideDateWindow.Code, before.Error.Code);

        Result atEnd = spec.Evaluate(CreateContext(evaluatedAt: BaseTime.AddHours(2)));
        Assert.True(atEnd.IsFailure);
        Assert.Equal(SpecificationErrors.OutsideDateWindow.Code, atEnd.Error.Code);
    }

    [Fact]
    public void MinimumBasketSpecification_EnforcesPerVendorSubtotalAndRefusalReason()
    {
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        MinimumBasketSpecification spec = MinimumBasketSpecification.Create(
            storeA,
            Egp(500)).Value;

        // Store A has 400 EGP, Store B has 300 EGP -> total cart is 700, but Store A is below 500
        PricingContext belowContext = CreateContext(
            lines:
            [
                Line(storeA, 400, 1),
                Line(storeB, 300, 1),
            ]);

        Result belowResult = spec.Evaluate(belowContext);
        Assert.True(belowResult.IsFailure);
        Assert.Equal(SpecificationErrors.MinimumBasketNotMet.Code, belowResult.Error.Code);

        PricingContext metContext = CreateContext(lines: [Line(storeA, 500, 1)]);
        Assert.True(spec.IsSatisfiedBy(metContext));

        // Currency mismatch fails cleanly
        PricingContext kwdContext = new(BaseTime, Currency.Kwd, []);
        Result mismatch = spec.Evaluate(kwdContext);
        Assert.True(mismatch.IsFailure);
        Assert.Equal(SpecificationErrors.CurrencyMismatch.Code, mismatch.Error.Code);
    }

    [Fact]
    public void CategorySpecification_MatchesAllowedCategoryAndRejectsEmptyConfig()
    {
        Assert.True(CategorySpecification.Create([]).IsFailure);
        Assert.True(CategorySpecification.Create([Guid.Empty]).IsFailure);

        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid fashion = Guid.CreateVersion7(BaseTime);
        Guid electronics = Guid.CreateVersion7(BaseTime);

        CategorySpecification spec = CategorySpecification.Create([fashion], storeA).Value;

        Assert.True(spec.IsSatisfiedBy(CreateContext(lines: [Line(storeA, 100, 1, fashion)])));

        Result miss = spec.Evaluate(CreateContext(lines: [Line(storeA, 100, 1, electronics)]));
        Assert.True(miss.IsFailure);
        Assert.Equal(SpecificationErrors.CategoryNotEligible.Code, miss.Error.Code);
    }

    [Fact]
    public void UserSegmentSpecification_ChecksFirstOrderAndNamedSegmentsCaseInsensitively()
    {
        UserSegmentSpecification firstOrder = UserSegmentSpecification.FirstOrder();
        Assert.True(firstOrder.IsSatisfiedBy(CreateContext(isFirstOrder: true)));

        Result repeatBuyer = firstOrder.Evaluate(CreateContext(isFirstOrder: false));
        Assert.True(repeatBuyer.IsFailure);
        Assert.Equal(SpecificationErrors.FirstOrderRequired.Code, repeatBuyer.Error.Code);

        Assert.True(UserSegmentSpecification.ForSegment("   ").IsFailure);

        UserSegmentSpecification vip = UserSegmentSpecification.ForSegment("VIP").Value;
        Assert.True(vip.IsSatisfiedBy(CreateContext(segments: new HashSet<string>(["vip"]))));
        Assert.False(vip.IsSatisfiedBy(CreateContext(segments: new HashSet<string>(["standard"]))));
    }

    [Fact]
    public void CompositeSpecifications_AndOrNot_EvaluateCorrectly()
    {
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid blockedCategory = Guid.CreateVersion7(BaseTime);
        Guid allowedCategory = Guid.CreateVersion7(BaseTime);

        IPricingSpecification minBasket = MinimumBasketSpecification.Create(storeA, Egp(500)).Value;
        IPricingSpecification firstOrder = UserSegmentSpecification.FirstOrder();
        IPricingSpecification blocked = CategorySpecification.Create([blockedCategory], storeA).Value;

        IPricingSpecification combined = minBasket.And(blocked.Not());
        Assert.True(combined.IsSatisfiedBy(CreateContext(lines: [Line(storeA, 600, 1, allowedCategory)])));
        Assert.False(combined.IsSatisfiedBy(CreateContext(lines: [Line(storeA, 600, 1, blockedCategory)])));

        IPricingSpecification either = minBasket.Or(firstOrder);
        Assert.True(either.IsSatisfiedBy(CreateContext(lines: [Line(storeA, 100, 1)], isFirstOrder: true)));
        Assert.False(either.IsSatisfiedBy(CreateContext(lines: [Line(storeA, 100, 1)], isFirstOrder: false)));
    }

    private static Money Egp(decimal amount) => Money.FromMajorUnits(amount, Currency.Egp).Value;

    private static PricingLine Line(Guid storeId, decimal unitPrice, int qty, Guid? categoryId = null) =>
        new(
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            storeId,
            categoryId ?? Guid.CreateVersion7(BaseTime),
            Quantity.CreatePositive(qty).Value,
            Egp(unitPrice));

    private static PricingContext CreateContext(
        DateTimeOffset? evaluatedAt = null,
        IReadOnlyList<PricingLine>? lines = null,
        bool isFirstOrder = false,
        IReadOnlySet<string>? segments = null) =>
        new(
            evaluatedAt ?? BaseTime,
            Currency.Egp,
            lines ?? [],
            isFirstOrder,
            segments);
}
