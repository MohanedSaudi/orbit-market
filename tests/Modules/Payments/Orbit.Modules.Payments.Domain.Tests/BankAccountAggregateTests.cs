using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Payouts.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class BankAccountAggregateTests
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Register_WithValidDetails_NormalizesIbanSets72hCoolingOffAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        Result<BankAccount> result = BankAccount.Register(
            vendorId,
            "  Cairo Crafts LLC  ",
            "  Commercial International Bank  ",
            " eg38 0019 0005 0000 0000 2631 8000 2 ",
            " cibeeGCX ",
            Currency.Egp,
            actorId,
            TimeSpan.FromHours(72),
            clock);

        Assert.True(result.IsSuccess);
        BankAccount account = result.Value;
        Assert.Equal(vendorId, account.VendorId);
        Assert.Equal("Cairo Crafts LLC", account.AccountHolderName);
        Assert.Equal("Commercial International Bank", account.BankName);
        Assert.Equal(ValidEgyptIban1, account.Iban);
        Assert.Equal("CIBEEGCX", account.SwiftBic);
        Assert.Equal(Currency.Egp, account.Currency);
        Assert.Equal(actorId, account.LastChangedByUserId);
        Assert.Equal(BaseNow, account.CreatedAt);
        Assert.Equal(BaseNow, account.UpdatedAt);
        Assert.Equal(BaseNow.AddHours(72), account.CoolingOffUntil);
        Assert.Equal("EG38****0002", account.GetMaskedIban());

        Assert.True(account.IsInCoolingOff(BaseNow));
        Assert.True(account.IsInCoolingOff(BaseNow.AddHours(72).AddSeconds(-1)));
        Assert.False(account.IsPayoutEligible(BaseNow.AddHours(72).AddSeconds(-1)));
        Assert.False(account.IsInCoolingOff(BaseNow.AddHours(72)));
        Assert.True(account.IsPayoutEligible(BaseNow.AddHours(72)));

        BankDetailsChangedDomainEvent evt = Assert.Single(
            account.DomainEvents.OfType<BankDetailsChangedDomainEvent>());
        Assert.Equal(account.Id, evt.BankAccountId);
        Assert.Equal(vendorId, evt.VendorId);
        Assert.Equal(actorId, evt.ChangedByUserId);
        Assert.Equal("EG38****0002", evt.MaskedIban);
        Assert.Equal("EGP", evt.CurrencyCode);
        Assert.Equal(BaseNow.AddHours(72), evt.CoolingOffUntil);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    [InlineData(48)]
    [InlineData(72)]
    public void Register_HonorsConfigurableCoolingOffPeriod(int hours)
    {
        FakeTimeProvider clock = new(BaseNow);

        Result<BankAccount> result = BankAccount.Register(
            Guid.CreateVersion7(),
            "Nile Textiles",
            "National Bank of Egypt",
            ValidEgyptIban1,
            null,
            Currency.Egp,
            Guid.CreateVersion7(),
            TimeSpan.FromHours(hours),
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(BaseNow.AddHours(hours), result.Value.CoolingOffUntil);
        Assert.Equal(hours == 0, result.Value.IsPayoutEligible(BaseNow));
    }

    [Fact]
    public void Register_WithNegativeCoolingOffOrInvalidIbanOrSwift_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        Assert.Equal(
            PayoutErrors.InvalidCoolingOffPeriod.Code,
            BankAccount.Register(vendorId, "Holder", "Bank", ValidEgyptIban1, null, Currency.Egp, actorId, TimeSpan.FromMinutes(-1), clock).Error.Code);

        // Wrong Mod-97 check digits (39 instead of 38)
        Assert.Equal(
            PayoutErrors.InvalidIban.Code,
            BankAccount.Register(vendorId, "Holder", "Bank", "EG390019000500000000263180002", null, Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);

        // Too short
        Assert.Equal(
            PayoutErrors.InvalidIban.Code,
            BankAccount.Register(vendorId, "Holder", "Bank", "EG380019", null, Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);

        // Invalid SWIFT length (9 chars instead of 8 or 11)
        Assert.Equal(
            PayoutErrors.InvalidSwiftBic.Code,
            BankAccount.Register(vendorId, "Holder", "Bank", ValidEgyptIban1, "CIBEEGCX1", Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);

        // Empty holder / bank / ids
        Assert.Equal(
            PayoutErrors.InvalidVendorId.Code,
            BankAccount.Register(Guid.Empty, "Holder", "Bank", ValidEgyptIban1, null, Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);
        Assert.Equal(
            PayoutErrors.InvalidChangedByUserId.Code,
            BankAccount.Register(vendorId, "Holder", "Bank", ValidEgyptIban1, null, Currency.Egp, Guid.Empty, TimeSpan.FromHours(72), clock).Error.Code);
        Assert.Equal(
            PayoutErrors.InvalidAccountHolderName.Code,
            BankAccount.Register(vendorId, "  ", "Bank", ValidEgyptIban1, null, Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);
        Assert.Equal(
            PayoutErrors.InvalidBankName.Code,
            BankAccount.Register(vendorId, "Holder", "", ValidEgyptIban1, null, Currency.Egp, actorId, TimeSpan.FromHours(72), clock).Error.Code);
    }

    [Fact]
    public void UpdateDetails_WhenDetailsChange_ResetsCoolingOffAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        BankAccount account = BankAccount.Register(
            vendorId,
            "Holder One",
            "CIB",
            ValidEgyptIban1,
            "CIBEEGCX",
            Currency.Egp,
            actorId,
            TimeSpan.FromHours(72),
            clock).Value;
        account.ClearDomainEvents();

        clock.Advance(TimeSpan.FromHours(80));
        Assert.True(account.IsPayoutEligible(clock.GetUtcNow()));

        Result update = account.UpdateDetails(
            "Holder Two",
            "Banque Misr",
            ValidEgyptIban2,
            "BMISEGCX123",
            Currency.Egp,
            actorId,
            TimeSpan.FromHours(72),
            clock);

        Assert.True(update.IsSuccess);
        Assert.Equal(ValidEgyptIban2, account.Iban);
        Assert.Equal("BMISEGCX123", account.SwiftBic);
        Assert.Equal(BaseNow.AddHours(80), account.UpdatedAt);
        Assert.Equal(BaseNow.AddHours(152), account.CoolingOffUntil);
        Assert.True(account.IsInCoolingOff(clock.GetUtcNow()));
        Assert.Single(account.DomainEvents.OfType<BankDetailsChangedDomainEvent>());
    }

    [Fact]
    public void UpdateDetails_WhenDetailsAreIdentical_IsIdempotentNoOpAndDoesNotExtendCoolingOff()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        BankAccount account = BankAccount.Register(
            vendorId,
            "Cairo Crafts LLC",
            "CIB",
            ValidEgyptIban1,
            "CIBEEGCX",
            Currency.Egp,
            actorId,
            TimeSpan.FromHours(72),
            clock).Value;
        account.ClearDomainEvents();

        clock.Advance(TimeSpan.FromHours(10));

        Result update = account.UpdateDetails(
            "  Cairo Crafts LLC ",
            " CIB ",
            "eg38 0019 0005 0000 0000 2631 8000 2",
            "cibeegcx",
            Currency.Egp,
            actorId,
            TimeSpan.FromHours(72),
            clock);

        Assert.True(update.IsSuccess);
        Assert.Equal(BaseNow.AddHours(72), account.CoolingOffUntil);
        Assert.Equal(BaseNow, account.UpdatedAt);
        Assert.Empty(account.DomainEvents);
    }
}
