using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Clicks;

namespace Orbit.Modules.Ads.Application.Clicks.RecordClick;

internal sealed class RecordClickCommandHandler(
    IClickTokenSigner tokenSigner,
    IClickFraudFilter fraudFilter,
    IAtomicBudgetCounter budgetCounter,
    IAtomicWalletDebit walletDebit,
    IClickLogWriter clickLogWriter,
    IAdsOutboxWriter outboxWriter,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<RecordClickCommandHandler> logger)
    : ICommandHandler<RecordClickCommand, RecordClickResult>
{
    public async Task<Result<RecordClickResult>> HandleAsync(
        RecordClickCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.clicks.record");

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<ClickTokenPayload> tokenResult = tokenSigner.Verify(request.ClickToken, now);
        if (tokenResult.IsFailure)
        {
            activity?.SetTag("orbit.ads.click_token_error", tokenResult.Error.Code);
            return tokenResult.Error;
        }

        ClickTokenPayload payload = tokenResult.Value;
        activity?.SetTag("orbit.ads.campaign_id", payload.CampaignId.Value);
        activity?.SetTag("orbit.ads.store_id", payload.StoreId);
        activity?.SetTag("orbit.ads.product_id", payload.ProductId);

        ClickFraudDecision fraudDecision = await fraudFilter
            .EvaluateAsync(payload, request.SessionId, request.UserAgent, now, cancellationToken)
            .ConfigureAwait(false);

        if (!fraudDecision.IsValid)
        {
            string reason = fraudDecision.Reason ?? "invalid_click";
            Result<AdClick> invalidClickResult = AdClick.CreateInvalid(
                payload,
                request.SessionId,
                request.IpHash,
                fraudDecision.Validity,
                reason,
                timeProvider);

            if (invalidClickResult.IsFailure)
            {
                return invalidClickResult.Error;
            }

            AdClick invalidClick = invalidClickResult.Value;
            await clickLogWriter.AddAsync(invalidClick, cancellationToken).ConfigureAwait(false);

            Result invalidFlush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
            if (invalidFlush.IsFailure)
            {
                return invalidFlush.Error;
            }

            AdsTelemetry.ClicksDiscarded.Add(
                1,
                new KeyValuePair<string, object?>("validity", fraudDecision.Validity.ToString()));
            AdsTelemetry.ClickDiscarded(
                logger,
                invalidClick.Id.Value,
                payload.CampaignId.Value,
                payload.StoreId,
                fraudDecision.Validity.ToString(),
                reason);

            return Result.Success(new RecordClickResult(
                invalidClick.Id.Value,
                payload.CampaignId.Value,
                payload.StoreId,
                payload.ProductId,
                Charged: false,
                Validity: fraudDecision.Validity.ToString(),
                InvalidReason: reason,
                ChargedAmountMinorUnits: 0,
                CurrencyCode: payload.ClickPrice.Currency.Code,
                WalletBalanceAfterMinorUnits: null));
        }

        DateOnly budgetDate = DateOnly.FromDateTime(now.UtcDateTime);

        // Canonical lock order: campaigns FIRST, ad_wallets SECOND.
        AtomicBudgetSpendResult budgetResult = await budgetCounter
            .TrySpendAsync(payload.CampaignId, payload.StoreId, payload.ClickPrice, budgetDate, cancellationToken)
            .ConfigureAwait(false);

        if (!budgetResult.IsSuccess)
        {
            Error budgetError = budgetResult.Error!;
            activity?.SetTag("orbit.ads.budget_error", budgetError.Code);
            return budgetError;
        }

        Result<AdClick> validClickResult = AdClick.CreateCharged(
            payload,
            request.SessionId,
            request.IpHash,
            timeProvider);
        if (validClickResult.IsFailure)
        {
            return validClickResult.Error;
        }

        AdClick validClick = validClickResult.Value;
        AtomicWalletDebitResult walletResult = await walletDebit
            .TryDebitAsync(payload.StoreId, payload.ClickPrice, $"click:{validClick.Id.Value:N}", cancellationToken)
            .ConfigureAwait(false);

        if (!walletResult.IsSuccess)
        {
            Error walletError = walletResult.Error!;
            activity?.SetTag("orbit.ads.wallet_error", walletError.Code);
            return walletError;
        }

        await clickLogWriter.AddAsync(validClick, cancellationToken).ConfigureAwait(false);

        if (budgetResult.ExhaustedNow)
        {
            Money dailyLimit = Money.FromMinorUnits(budgetResult.LimitMinorUnits, payload.ClickPrice.Currency).Value;
            outboxWriter.EnqueueCampaignBudgetExhausted(
                payload.CampaignId,
                payload.StoreId,
                budgetResult.BudgetDate,
                dailyLimit,
                now);
        }

        if (walletResult.LowBalanceTriggered && walletResult.WalletId is not null && walletResult.Currency is not null)
        {
            Money balanceAfter = Money.FromMinorUnits(walletResult.BalanceAfterMinorUnits, walletResult.Currency).Value;
            Money threshold = Money.FromMinorUnits(walletResult.LowBalanceThresholdMinorUnits, walletResult.Currency).Value;
            outboxWriter.EnqueueAdWalletLow(
                walletResult.WalletId,
                payload.StoreId,
                balanceAfter,
                threshold,
                now);
        }

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        AdsTelemetry.ClicksCharged.Add(
            1,
            new KeyValuePair<string, object?>("currency", payload.ClickPrice.Currency.Code));
        AdsTelemetry.ClickCharged(
            logger,
            validClick.Id.Value,
            payload.CampaignId.Value,
            payload.StoreId,
            payload.ClickPrice.MinorUnits,
            payload.ClickPrice.Currency.Code,
            walletResult.BalanceAfterMinorUnits);

        return Result.Success(new RecordClickResult(
            validClick.Id.Value,
            payload.CampaignId.Value,
            payload.StoreId,
            payload.ProductId,
            Charged: true,
            Validity: nameof(ClickValidity.Valid),
            InvalidReason: null,
            ChargedAmountMinorUnits: payload.ClickPrice.MinorUnits,
            CurrencyCode: payload.ClickPrice.Currency.Code,
            WalletBalanceAfterMinorUnits: walletResult.BalanceAfterMinorUnits));
    }
}
