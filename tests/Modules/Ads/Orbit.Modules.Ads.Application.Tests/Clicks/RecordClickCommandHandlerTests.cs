using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Application.Clicks.RecordClick;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Clicks.Events;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.Tests.Clicks;

public sealed class RecordClickCommandHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);
    private static readonly byte[] SigningKey = "orbit-ads-test-signing-key-32bytes!!"u8.ToArray();

    private static (string Token, ClickTokenPayload Payload, HmacClickTokenSigner Signer) CreateSignedToken(
        FakeTimeProvider clock,
        long priceMinor = 250L,
        TimeSpan? ttl = null)
    {
        HmacClickTokenSigner signer = new(SigningKey);
        DateTimeOffset now = clock.GetUtcNow();
        ClickTokenPayload payload = new(
            Guid.CreateVersion7(now),
            CampaignId.New(clock),
            Guid.CreateVersion7(now),
            Guid.CreateVersion7(now),
            SlotPosition: 1,
            Money.FromMinorUnits(priceMinor, Currency.Egp).Value,
            now.AddSeconds(-5),
            now.Add(ttl ?? TimeSpan.FromMinutes(10)));

        return (signer.Sign(payload), payload, signer);
    }

    [Fact]
    public async Task HandleAsync_InvalidToken_ReturnsInvalidClickTokenAndDoesNotTouchCounters()
    {
        FakeTimeProvider clock = new(BaseTime);
        HmacClickTokenSigner signer = new(SigningKey);
        StubFraudFilter fraud = new(ClickFraudDecision.Valid());
        StubBudgetCounter budget = new();
        StubWalletDebit wallet = new();
        StubClickLogWriter clickLog = new();
        StubOutboxWriter outbox = new();
        FakeAdsUnitOfWork uow = new();

        RecordClickCommandHandler handler = new(
            signer,
            fraud,
            budget,
            wallet,
            clickLog,
            outbox,
            uow,
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand("not-a-valid-token", "sess-1", "Mozilla/5.0", null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuctionErrors.InvalidClickToken, result.Error);
        Assert.Equal(0, fraud.CallCount);
        Assert.Equal(0, budget.CallCount);
        Assert.Equal(0, wallet.CallCount);
        Assert.Empty(clickLog.Clicks);
    }

    [Fact]
    public async Task HandleAsync_ExpiredToken_ReturnsExpiredClickToken()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, _, HmacClickTokenSigner signer) = CreateSignedToken(clock, ttl: TimeSpan.FromMinutes(1));
        clock.Advance(TimeSpan.FromMinutes(2));

        RecordClickCommandHandler handler = new(
            signer,
            new StubFraudFilter(ClickFraudDecision.Valid()),
            new StubBudgetCounter(),
            new StubWalletDebit(),
            new StubClickLogWriter(),
            new StubOutboxWriter(),
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-1", "Mozilla/5.0", null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuctionErrors.ExpiredClickToken, result.Error);
    }

    [Fact]
    public async Task HandleAsync_DuplicateSession_RecordsInvalidClickWithZeroChargeAndSkipsBudgetAndWallet()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, ClickTokenPayload payload, HmacClickTokenSigner signer) = CreateSignedToken(clock, 300L);
        StubFraudFilter fraud = new(ClickFraudDecision.Invalid(ClickValidity.DuplicateSession, "duplicate_session_within_window"));
        StubBudgetCounter budget = new();
        StubWalletDebit wallet = new();
        StubClickLogWriter clickLog = new();
        StubOutboxWriter outbox = new();
        FakeAdsUnitOfWork uow = new();

        RecordClickCommandHandler handler = new(
            signer,
            fraud,
            budget,
            wallet,
            clickLog,
            outbox,
            uow,
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-dup", "Mozilla/5.0", "ip-hash-1"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Charged);
        Assert.Equal(0L, result.Value.ChargedAmountMinorUnits);
        Assert.Equal(nameof(ClickValidity.DuplicateSession), result.Value.Validity);
        Assert.Equal("duplicate_session_within_window", result.Value.InvalidReason);
        Assert.Equal(0, budget.CallCount);
        Assert.Equal(0, wallet.CallCount);

        AdClick logged = Assert.Single(clickLog.Clicks);
        Assert.Equal(payload.CampaignId, logged.CampaignId);
        Assert.Equal(ClickValidity.DuplicateSession, logged.Validity);
        Assert.Equal(0L, logged.ChargedAmount.MinorUnits);
        Assert.Single(logged.DomainEvents.OfType<InvalidClickDiscardedDomainEvent>());
        Assert.Equal(1, uow.FlushCalls);
    }

    [Fact]
    public async Task HandleAsync_BotUserAgent_RecordsInvalidClickWithZeroCharge()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, _, HmacClickTokenSigner signer) = CreateSignedToken(clock, 300L);
        StubFraudFilter fraud = new(ClickFraudDecision.Invalid(ClickValidity.Bot, "bot_user_agent"));
        StubBudgetCounter budget = new();
        StubWalletDebit wallet = new();
        StubClickLogWriter clickLog = new();

        RecordClickCommandHandler handler = new(
            signer,
            fraud,
            budget,
            wallet,
            clickLog,
            new StubOutboxWriter(),
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-bot", "Googlebot/2.1", null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Charged);
        Assert.Equal(nameof(ClickValidity.Bot), result.Value.Validity);
        Assert.Equal(0L, result.Value.ChargedAmountMinorUnits);
        Assert.Equal(0, budget.CallCount);
        Assert.Equal(0, wallet.CallCount);
        Assert.Single(clickLog.Clicks);
    }

    [Fact]
    public async Task HandleAsync_ValidClick_DebitsBudgetThenWalletAndEnqueuesThresholdEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, ClickTokenPayload payload, HmacClickTokenSigner signer) = CreateSignedToken(clock, 250L);
        List<string> callOrder = [];

        StubBudgetCounter budget = new(
            onCall: () => callOrder.Add("budget"),
            result: AtomicBudgetSpendResult.Success(
                payload.CampaignId,
                payload.StoreId,
                limitMinorUnits: 1000L,
                spentMinorUnits: 1000L,
                budgetDate: DateOnly.FromDateTime(BaseTime.UtcDateTime),
                exhaustedNow: true));

        AdWalletId walletId = AdWalletId.New(clock);
        StubWalletDebit wallet = new(
            onCall: () => callOrder.Add("wallet"),
            result: AtomicWalletDebitResult.Success(
                walletId,
                payload.StoreId,
                balanceAfterMinorUnits: 500L,
                lowBalanceThresholdMinorUnits: 1000L,
                currency: Currency.Egp,
                lowBalanceTriggered: true));

        StubClickLogWriter clickLog = new();
        StubOutboxWriter outbox = new();
        FakeAdsUnitOfWork uow = new();

        RecordClickCommandHandler handler = new(
            signer,
            new StubFraudFilter(ClickFraudDecision.Valid()),
            budget,
            wallet,
            clickLog,
            outbox,
            uow,
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-valid", "Mozilla/5.0", "ip-1"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Charged);
        Assert.Equal(250L, result.Value.ChargedAmountMinorUnits);
        Assert.Equal(500L, result.Value.WalletBalanceAfterMinorUnits);
        Assert.Equal(["budget", "wallet"], callOrder);

        AdClick logged = Assert.Single(clickLog.Clicks);
        Assert.Equal(ClickValidity.Valid, logged.Validity);
        Assert.Equal(250L, logged.ChargedAmount.MinorUnits);
        Assert.Single(logged.DomainEvents.OfType<AdClickChargedDomainEvent>());
        Assert.Equal(1, outbox.BudgetExhaustedCount);
        Assert.Equal(1, outbox.WalletLowCount);
        Assert.Equal(1, uow.FlushCalls);
    }

    [Fact]
    public async Task HandleAsync_BudgetExceeded_ReturnsFailureWithoutDebitingWallet()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, _, HmacClickTokenSigner signer) = CreateSignedToken(clock, 250L);
        StubBudgetCounter budget = new(result: AtomicBudgetSpendResult.Failure(CampaignErrors.DailyBudgetExceeded));
        StubWalletDebit wallet = new();
        StubClickLogWriter clickLog = new();

        RecordClickCommandHandler handler = new(
            signer,
            new StubFraudFilter(ClickFraudDecision.Valid()),
            budget,
            wallet,
            clickLog,
            new StubOutboxWriter(),
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-budget-out", "Mozilla/5.0", null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.DailyBudgetExceeded, result.Error);
        Assert.Equal(0, wallet.CallCount);
        Assert.Empty(clickLog.Clicks);
    }

    [Fact]
    public async Task HandleAsync_InsufficientWalletBalance_ReturnsFailureWithoutLoggingClick()
    {
        FakeTimeProvider clock = new(BaseTime);
        (string token, ClickTokenPayload payload, HmacClickTokenSigner signer) = CreateSignedToken(clock, 250L);
        StubBudgetCounter budget = new(result: AtomicBudgetSpendResult.Success(
            payload.CampaignId,
            payload.StoreId,
            1000L,
            250L,
            DateOnly.FromDateTime(BaseTime.UtcDateTime),
            exhaustedNow: false));
        StubWalletDebit wallet = new(result: AtomicWalletDebitResult.Failure(WalletErrors.InsufficientBalance));
        StubClickLogWriter clickLog = new();

        RecordClickCommandHandler handler = new(
            signer,
            new StubFraudFilter(ClickFraudDecision.Valid()),
            budget,
            wallet,
            clickLog,
            new StubOutboxWriter(),
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<RecordClickCommandHandler>.Instance);

        Result<RecordClickResult> result = await handler.HandleAsync(
            new RecordClickCommand(token, "sess-wallet-out", "Mozilla/5.0", null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.InsufficientBalance, result.Error);
        Assert.Empty(clickLog.Clicks);
    }

    [Fact]
    public void Validator_RejectsEmptyTokenOrSessionId()
    {
        RecordClickCommandValidator validator = new();

        Assert.False(validator.Validate(new RecordClickCommand("", "sess-1", null, null)).IsValid);
        Assert.False(validator.Validate(new RecordClickCommand("tok", "", null, null)).IsValid);
        Assert.True(validator.Validate(new RecordClickCommand("tok", "sess-1", "Mozilla/5.0", "hash")).IsValid);
    }

    private sealed class StubFraudFilter(ClickFraudDecision decision) : IClickFraudFilter
    {
        public int CallCount { get; private set; }

        public Task<ClickFraudDecision> EvaluateAsync(
            ClickTokenPayload payload,
            string sessionId,
            string? userAgent,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(decision);
        }
    }

    private sealed class StubBudgetCounter(
        Action? onCall = null,
        AtomicBudgetSpendResult? result = null) : IAtomicBudgetCounter
    {
        public int CallCount { get; private set; }

        public Task<AtomicBudgetSpendResult> TrySpendAsync(
            CampaignId campaignId,
            Guid storeId,
            Money amount,
            DateOnly budgetDate,
            CancellationToken cancellationToken)
        {
            CallCount++;
            onCall?.Invoke();
            return Task.FromResult(result ?? AtomicBudgetSpendResult.Failure(CampaignErrors.DailyBudgetExceeded));
        }
    }

    private sealed class StubWalletDebit(
        Action? onCall = null,
        AtomicWalletDebitResult? result = null) : IAtomicWalletDebit
    {
        public int CallCount { get; private set; }

        public Task<AtomicWalletDebitResult> TryDebitAsync(
            Guid storeId,
            Money amount,
            string reference,
            CancellationToken cancellationToken)
        {
            CallCount++;
            onCall?.Invoke();
            return Task.FromResult(result ?? AtomicWalletDebitResult.Failure(WalletErrors.InsufficientBalance));
        }
    }

    private sealed class StubClickLogWriter : IClickLogWriter
    {
        public List<AdClick> Clicks { get; } = [];

        public Task AddAsync(AdClick click, CancellationToken cancellationToken)
        {
            Clicks.Add(click);
            return Task.CompletedTask;
        }
    }

    private sealed class StubOutboxWriter : IAdsOutboxWriter
    {
        public int BudgetExhaustedCount { get; private set; }

        public int WalletLowCount { get; private set; }

        public void EnqueueCampaignBudgetExhausted(
            CampaignId campaignId,
            Guid storeId,
            DateOnly budgetDate,
            Money dailyLimit,
            DateTimeOffset occurredAt) => BudgetExhaustedCount++;

        public void EnqueueAdWalletLow(
            AdWalletId walletId,
            Guid storeId,
            Money balance,
            Money threshold,
            DateTimeOffset occurredAt) => WalletLowCount++;

        public void EnqueueCampaignActivated(CampaignId campaignId, Guid storeId, DateTimeOffset occurredAt)
        {
        }

        public void EnqueueAdSpendSettled(
            Guid settlementBatchId,
            CampaignId campaignId,
            Guid storeId,
            int clickCount,
            Money totalAmount,
            DateTimeOffset periodStartsAt,
            DateTimeOffset periodEndsAt,
            DateTimeOffset occurredAt)
        {
        }
    }
}
