using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Domain.Tests.Commission;

public sealed class CategoryCommissionRateTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidFashionRateAndMinItemFee_Succeeds()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid categoryId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();
        Money minFee = Money.FromMinorUnits(500, Currency.Egp).Value;

        Result<CategoryCommissionRate> result = CategoryCommissionRate.Create(
            categoryId,
            "  Fashion  ",
            0.12m,
            minFee,
            actorId,
            clock);

        Assert.True(result.IsSuccess);
        CategoryCommissionRate rate = result.Value;
        Assert.Equal(categoryId, rate.CategoryId);
        Assert.Equal("Fashion", rate.CategoryName);
        Assert.Equal(0.12m, rate.BaseRate);
        Assert.Equal(minFee, rate.MinItemFee);
        Assert.Equal(actorId, rate.UpdatedBy);
        Assert.Equal(BaseNow, rate.CreatedAt);
        Assert.Equal(BaseNow, rate.UpdatedAt);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Create_WithOutOfRangeBaseRate_ReturnsValidationError(decimal invalidRate)
    {
        FakeTimeProvider clock = new(BaseNow);
        Result<CategoryCommissionRate> result = CategoryCommissionRate.Create(
            Guid.CreateVersion7(),
            "Fashion",
            invalidRate,
            Money.Zero(Currency.Egp),
            Guid.CreateVersion7(),
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(CommissionErrors.InvalidBaseRate.Code, result.Error.Code);
    }

    [Fact]
    public void Create_WithEmptyCategoryOrActorId_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseNow);

        Assert.Equal(
            CommissionErrors.InvalidCategoryId.Code,
            CategoryCommissionRate.Create(
                Guid.Empty,
                "Electronics",
                0.06m,
                Money.Zero(Currency.Egp),
                Guid.CreateVersion7(),
                clock).Error.Code);

        Assert.Equal(
            CommissionErrors.InvalidActorId.Code,
            CategoryCommissionRate.Create(
                Guid.CreateVersion7(),
                "Electronics",
                0.06m,
                Money.Zero(Currency.Egp),
                Guid.Empty,
                clock).Error.Code);
    }

    [Fact]
    public void Update_WithValidValues_UpdatesRateMinFeeAndTimestamp()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid actor1 = Guid.CreateVersion7();
        Guid actor2 = Guid.CreateVersion7();

        CategoryCommissionRate rate = CategoryCommissionRate.Create(
            Guid.CreateVersion7(),
            "Groceries",
            0.05m,
            Money.Zero(Currency.Egp),
            actor1,
            clock).Value;

        clock.Advance(TimeSpan.FromHours(2));
        Money newMinFee = Money.FromMinorUnits(250, Currency.Egp).Value;

        Result updateResult = rate.Update(0.06m, newMinFee, "Fresh Groceries", actor2, clock);

        Assert.True(updateResult.IsSuccess);
        Assert.Equal(0.06m, rate.BaseRate);
        Assert.Equal(newMinFee, rate.MinItemFee);
        Assert.Equal("Fresh Groceries", rate.CategoryName);
        Assert.Equal(actor2, rate.UpdatedBy);
        Assert.Equal(BaseNow.AddHours(2), rate.UpdatedAt);
    }
}
