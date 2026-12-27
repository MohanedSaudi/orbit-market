using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.Clicks;

internal sealed record ClickFraudDecision(bool IsValid, ClickValidity Validity, string? Reason)
{
    public static ClickFraudDecision Valid() => new(true, ClickValidity.Valid, null);

    public static ClickFraudDecision Invalid(ClickValidity validity, string reason) => new(false, validity, reason);
}

internal interface IClickFraudFilter
{
    Task<ClickFraudDecision> EvaluateAsync(
        ClickTokenPayload payload,
        string sessionId,
        string? userAgent,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}

internal interface IClickTelemetryHasher
{
    string ComputeIpHash(string remoteIp);

    string ComputeSessionFingerprint(string remoteIp, string? userAgent);

    bool TryVerifySignedSessionCookie(string? cookieValue, out string sessionId);
}

internal sealed record AtomicBudgetSpendResult(
    bool IsSuccess,
    Error? Error,
    CampaignId? CampaignId,
    Guid StoreId,
    long LimitMinorUnits,
    long SpentMinorUnits,
    DateOnly BudgetDate,
    bool ExhaustedNow)
{
    public static AtomicBudgetSpendResult Success(
        CampaignId campaignId,
        Guid storeId,
        long limitMinorUnits,
        long spentMinorUnits,
        DateOnly budgetDate,
        bool exhaustedNow) =>
        new(true, null, campaignId, storeId, limitMinorUnits, spentMinorUnits, budgetDate, exhaustedNow);

    public static AtomicBudgetSpendResult Failure(Error error) =>
        new(false, error, null, Guid.Empty, 0, 0, default, false);
}

internal interface IAtomicBudgetCounter
{
    Task<AtomicBudgetSpendResult> TrySpendAsync(
        CampaignId campaignId,
        Guid storeId,
        Money amount,
        DateOnly budgetDate,
        CancellationToken cancellationToken);
}

internal sealed record AtomicWalletDebitResult(
    bool IsSuccess,
    Error? Error,
    AdWalletId? WalletId,
    Guid StoreId,
    long BalanceAfterMinorUnits,
    long LowBalanceThresholdMinorUnits,
    Currency? Currency,
    bool LowBalanceTriggered)
{
    public static AtomicWalletDebitResult Success(
        AdWalletId walletId,
        Guid storeId,
        long balanceAfterMinorUnits,
        long lowBalanceThresholdMinorUnits,
        Currency currency,
        bool lowBalanceTriggered) =>
        new(true, null, walletId, storeId, balanceAfterMinorUnits, lowBalanceThresholdMinorUnits, currency, lowBalanceTriggered);

    public static AtomicWalletDebitResult Failure(Error error) =>
        new(false, error, null, Guid.Empty, 0, 0, null, false);
}

internal interface IAtomicWalletDebit
{
    Task<AtomicWalletDebitResult> TryDebitAsync(
        Guid storeId,
        Money amount,
        string reference,
        CancellationToken cancellationToken);
}

internal interface IClickLogWriter
{
    Task AddAsync(AdClick click, CancellationToken cancellationToken);
}

internal interface IAdsOutboxWriter
{
    void EnqueueCampaignBudgetExhausted(
        CampaignId campaignId,
        Guid storeId,
        DateOnly budgetDate,
        Money dailyLimit,
        DateTimeOffset occurredAt);

    void EnqueueAdWalletLow(
        AdWalletId walletId,
        Guid storeId,
        Money balance,
        Money threshold,
        DateTimeOffset occurredAt);

    void EnqueueCampaignActivated(
        CampaignId campaignId,
        Guid storeId,
        DateTimeOffset occurredAt);

    void EnqueueAdSpendSettled(
        Guid settlementBatchId,
        CampaignId campaignId,
        Guid storeId,
        int clickCount,
        Money totalAmount,
        DateTimeOffset periodStartsAt,
        DateTimeOffset periodEndsAt,
        DateTimeOffset occurredAt);
}
