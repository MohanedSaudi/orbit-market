using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Domain.Wallet.Events;

namespace Orbit.Modules.Ads.Domain.Tests.Wallet;

public sealed class AdWalletTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidStoreAndCurrency_InitializesZeroBalanceWallet()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7();
        Money threshold = Money.FromMajorUnits(100m, Currency.Egp).Value;

        Result<AdWallet> result = AdWallet.Create(storeId, Currency.Egp, threshold, clock);

        Assert.True(result.IsSuccess);
        AdWallet wallet = result.Value;
        Assert.Equal(storeId, wallet.StoreId);
        Assert.Equal(Money.Zero(Currency.Egp), wallet.Balance);
        Assert.Equal(threshold, wallet.LowBalanceThreshold);
        Assert.Empty(wallet.Entries);
        Assert.Equal(BaseTime, wallet.CreatedAt);
    }

    [Fact]
    public void Create_WithEmptyStoreId_ReturnsInvalidStoreId()
    {
        FakeTimeProvider clock = new(BaseTime);

        Result<AdWallet> result = AdWallet.Create(Guid.Empty, Currency.Egp, null, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.InvalidStoreId, result.Error);
    }

    [Fact]
    public void Create_WithMismatchedThresholdCurrency_ReturnsCurrencyMismatch()
    {
        FakeTimeProvider clock = new(BaseTime);
        Money usdThreshold = Money.FromMajorUnits(50m, Currency.Usd).Value;

        Result<AdWallet> result = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, usdThreshold, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.CurrencyMismatch, result.Error);
    }

    [Fact]
    public void TopUp_WithPositiveAmount_CreditsBalanceAppendsEntryAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;
        Money amount = Money.FromMajorUnits(500m, Currency.Egp).Value;

        clock.Advance(TimeSpan.FromMinutes(5));
        Result<WalletEntry> result = wallet.TopUp(amount, "paymob-tx-1", WalletEntryKind.TopUp, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(amount, wallet.Balance);
        Assert.Single(wallet.Entries);
        Assert.Equal(WalletEntryDirection.Credit, result.Value.Direction);
        Assert.Equal(amount, result.Value.BalanceAfter);

        AdWalletToppedUpDomainEvent domainEvent = Assert.Single(wallet.DomainEvents.OfType<AdWalletToppedUpDomainEvent>());
        Assert.Equal(wallet.Id, domainEvent.WalletId);
        Assert.Equal(wallet.StoreId, domainEvent.StoreId);
        Assert.Equal(amount, domainEvent.Amount);
        Assert.Equal(amount, domainEvent.NewBalance);
    }

    [Fact]
    public void TopUp_WithZeroAmount_ReturnsNonPositiveAmount()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;

        Result<WalletEntry> result = wallet.TopUp(Money.Zero(Currency.Egp), "ref-1", WalletEntryKind.TopUp, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.NonPositiveAmount, result.Error);
    }

    [Fact]
    public void Debit_WhenBalanceInsufficient_ReturnsInsufficientBalance()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;
        wallet.TopUp(Money.FromMajorUnits(100m, Currency.Egp).Value, "topup-1", WalletEntryKind.TopUp, clock);

        Result<WalletEntry> result = wallet.Debit(
            Money.FromMajorUnits(150m, Currency.Egp).Value,
            "booking-1",
            WalletEntryKind.PlacementBookingFee,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.InsufficientBalance, result.Error);
        Assert.Equal(Money.FromMajorUnits(100m, Currency.Egp).Value, wallet.Balance);
    }

    [Fact]
    public void Debit_WhenBalanceDropsToOrBelowThreshold_RaisesAdWalletLowDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Money threshold = Money.FromMajorUnits(100m, Currency.Egp).Value;
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, threshold, clock).Value;
        wallet.TopUp(Money.FromMajorUnits(250m, Currency.Egp).Value, "topup-1", WalletEntryKind.TopUp, clock);
        wallet.ClearDomainEvents();

        Result<WalletEntry> result = wallet.Debit(
            Money.FromMajorUnits(175m, Currency.Egp).Value,
            "click-batch-1",
            WalletEntryKind.ClickCharge,
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(Money.FromMajorUnits(75m, Currency.Egp).Value, wallet.Balance);

        AdWalletLowDomainEvent lowEvent = Assert.Single(wallet.DomainEvents.OfType<AdWalletLowDomainEvent>());
        Assert.Equal(wallet.Id, lowEvent.WalletId);
        Assert.Equal(Money.FromMajorUnits(75m, Currency.Egp).Value, lowEvent.Balance);
        Assert.Equal(threshold, lowEvent.Threshold);
    }

    [Fact]
    public void Debit_WithBlankReferenceOrMismatchedCurrency_Rejects()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;
        wallet.TopUp(Money.FromMajorUnits(200m, Currency.Egp).Value, "topup-1", WalletEntryKind.TopUp, clock);

        Result<WalletEntry> blankRef = wallet.Debit(Money.FromMajorUnits(10m, Currency.Egp).Value, "  ", WalletEntryKind.ClickCharge, clock);
        Result<WalletEntry> wrongCurrency = wallet.Debit(Money.FromMajorUnits(10m, Currency.Usd).Value, "ref", WalletEntryKind.ClickCharge, clock);

        Assert.Equal(WalletErrors.InvalidReference, blankRef.Error);
        Assert.Equal(WalletErrors.CurrencyMismatch, wrongCurrency.Error);
    }

    [Fact]
    public void UpdateLowBalanceThreshold_WithSameCurrency_UpdatesThreshold()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;
        Money nextThreshold = Money.FromMajorUnits(250m, Currency.Egp).Value;

        Result result = wallet.UpdateLowBalanceThreshold(nextThreshold, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(nextThreshold, wallet.LowBalanceThreshold);
    }

    [Fact]
    public void Refund_WithPositiveAmount_CreditsBalanceAppendsEntryWithoutRaisingToppedUpEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;
        wallet.TopUp(Money.FromMajorUnits(500m, Currency.Egp).Value, "topup-1", WalletEntryKind.TopUp, clock);
        wallet.Debit(Money.FromMajorUnits(350m, Currency.Egp).Value, "booking-1", WalletEntryKind.PlacementBookingFee, clock);
        wallet.ClearDomainEvents();

        Money refundAmount = Money.FromMajorUnits(200m, Currency.Egp).Value;
        clock.Advance(TimeSpan.FromHours(1));
        Result<WalletEntry> result = wallet.Refund(refundAmount, "refund-booking-1", WalletEntryKind.PlacementRefund, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(Money.FromMajorUnits(350m, Currency.Egp).Value, wallet.Balance);
        Assert.Equal(WalletEntryDirection.Credit, result.Value.Direction);
        Assert.Equal(WalletEntryKind.PlacementRefund, result.Value.Kind);
        Assert.Equal(Money.FromMajorUnits(350m, Currency.Egp).Value, result.Value.BalanceAfter);
        Assert.Empty(wallet.DomainEvents);
    }

    [Fact]
    public void Refund_WithNonPositiveOrMismatchedCurrency_Rejects()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdWallet wallet = AdWallet.Create(Guid.CreateVersion7(), Currency.Egp, null, clock).Value;

        Result<WalletEntry> zero = wallet.Refund(Money.Zero(Currency.Egp), "refund-1", WalletEntryKind.PlacementRefund, clock);
        Result<WalletEntry> mismatch = wallet.Refund(Money.FromMajorUnits(10m, Currency.Usd).Value, "refund-1", WalletEntryKind.PlacementRefund, clock);

        Assert.Equal(WalletErrors.NonPositiveAmount, zero.Error);
        Assert.Equal(WalletErrors.CurrencyMismatch, mismatch.Error);
    }
}
