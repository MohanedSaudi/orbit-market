using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class AdLedgerJournalEntryTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PostAdTopUp_WithValidInputs_PostsBalancedEntryAndRaisesAdTopUpPaidDomainEvent()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid paymentIntentId = Guid.CreateVersion7();
        LedgerAccountId platformCashId = LedgerAccountId.New(clock);
        LedgerAccountId adWalletLiabilityId = LedgerAccountId.New(clock);
        Money amount = Money.FromMinorUnits(50_000, Currency.Egp).Value;

        Result<JournalEntry> result = JournalEntry.PostAdTopUp(
            topUpId,
            storeId,
            paymentIntentId,
            platformCashId,
            adWalletLiabilityId,
            amount,
            $"ad-topup:{topUpId:N}",
            "Vendor ad wallet top-up",
            clock);

        Assert.True(result.IsSuccess);
        JournalEntry entry = result.Value;
        Assert.Equal("AdTopUp", entry.ReferenceType);
        Assert.Equal(topUpId.ToString("D"), entry.ReferenceId);
        Assert.Equal(amount, entry.TotalDebits);
        Assert.Equal(amount, entry.TotalCredits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == platformCashId && l.Debit == amount);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == adWalletLiabilityId && l.Credit == amount);

        AdTopUpPaidDomainEvent ev = Assert.Single(entry.DomainEvents.OfType<AdTopUpPaidDomainEvent>());
        Assert.Equal(entry.Id, ev.JournalEntryId);
        Assert.Equal(topUpId, ev.TopUpId);
        Assert.Equal(storeId, ev.StoreId);
        Assert.Equal(paymentIntentId, ev.PaymentIntentId);
        Assert.Equal(amount, ev.Amount);
    }

    [Fact]
    public void PostAdTopUp_WithEmptyIdsOrNonPositiveAmount_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId cashId = LedgerAccountId.New(clock);
        LedgerAccountId walletId = LedgerAccountId.New(clock);
        Money positive = Money.FromMinorUnits(1_000, Currency.Egp).Value;

        Assert.True(JournalEntry.PostAdTopUp(Guid.Empty, Guid.CreateVersion7(), Guid.CreateVersion7(), cashId, walletId, positive, "k1", "d", clock).IsFailure);
        Assert.True(JournalEntry.PostAdTopUp(Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), cashId, walletId, positive, "k2", "d", clock).IsFailure);
        Assert.True(JournalEntry.PostAdTopUp(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty, cashId, walletId, positive, "k3", "d", clock).IsFailure);
        Assert.True(JournalEntry.PostAdTopUp(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), cashId, walletId, Money.Zero(Currency.Egp), "k4", "d", clock).IsFailure);
    }

    [Fact]
    public void PostAdRevenueRecognition_WithThreeDecimalCurrency_PostsBalancedLiabilityToRevenueEntry()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid batchId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        LedgerAccountId adWalletLiabilityId = LedgerAccountId.New(clock);
        LedgerAccountId adRevenueId = LedgerAccountId.New(clock);
        Money amount = Money.FromMinorUnits(2_575, Currency.Kwd).Value;

        Result<JournalEntry> result = JournalEntry.PostAdRevenueRecognition(
            "AdSpendSettled",
            batchId.ToString("D"),
            storeId,
            adWalletLiabilityId,
            adRevenueId,
            amount,
            $"ad-spend-settled:{batchId:N}",
            "Hourly ad spend settlement",
            "Ad wallet debited for settled clicks",
            "Platform ad revenue recognized",
            clock);

        Assert.True(result.IsSuccess);
        JournalEntry entry = result.Value;
        Assert.Equal("AdSpendSettled", entry.ReferenceType);
        Assert.Equal(Currency.Kwd, entry.Currency);
        Assert.Equal(amount, entry.TotalDebits);
        Assert.Equal(amount, entry.TotalCredits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == adWalletLiabilityId && l.Debit == amount);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == adRevenueId && l.Credit == amount);
    }

    [Fact]
    public void PostAdRevenueRecognition_WithEmptyStoreId_ReturnsInvalidOwnerId()
    {
        FakeTimeProvider clock = new(BaseUtc);
        LedgerAccountId walletId = LedgerAccountId.New(clock);
        LedgerAccountId revenueId = LedgerAccountId.New(clock);
        Money amount = Money.FromMinorUnits(500, Currency.Egp).Value;

        Result<JournalEntry> result = JournalEntry.PostAdRevenueRecognition(
            "PlacementBooked",
            Guid.CreateVersion7().ToString("D"),
            Guid.Empty,
            walletId,
            revenueId,
            amount,
            "placement-booked:1",
            "Placement booking",
            "Ad wallet debited",
            "Ad revenue credited",
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(LedgerErrors.InvalidOwnerId, result.Error);
    }
}
