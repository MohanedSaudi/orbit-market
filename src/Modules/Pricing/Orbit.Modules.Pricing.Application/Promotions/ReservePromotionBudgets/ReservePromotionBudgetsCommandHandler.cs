using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;

internal sealed class ReservePromotionBudgetsCommandHandler(
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    TimeProvider timeProvider,
    IPricingOutbox? outbox = null,
    ILogger<ReservePromotionBudgetsCommandHandler>? logger = null)
    : ICommandHandler<ReservePromotionBudgetsCommand, ReservePromotionBudgetsResultDto>
{
    public async Task<Result<ReservePromotionBudgetsResultDto>> HandleAsync(
        ReservePromotionBudgetsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.reserve_promotion_budgets");
        activity?.SetTag("orbit.pricing.order_group_id", request.OrderGroupId);
        activity?.SetTag("orbit.pricing.promotion_count", request.Lines.Count);

        List<AtomicPromotionBudgetRequest> budgetRequests = new(request.Lines.Count);
        List<PromotionId> promotionIds = new(request.Lines.Count);
        foreach (PromotionBudgetLineDto line in request.Lines)
        {
            Result<Currency> currencyResult = Currency.FromCode(line.CurrencyCode);
            if (currencyResult.IsFailure)
            {
                return Result.Failure<ReservePromotionBudgetsResultDto>(currencyResult.Error);
            }

            Result<Money> amountResult = Money.FromMinorUnits(line.AmountMinorUnits, currencyResult.Value);
            if (amountResult.IsFailure || amountResult.Value.IsZero)
            {
                return Result.Failure<ReservePromotionBudgetsResultDto>(PromotionErrors.InvalidBudget);
            }

            PromotionId promotionId = PromotionId.From(line.PromotionId);
            promotionIds.Add(promotionId);
            budgetRequests.Add(new AtomicPromotionBudgetRequest(promotionId, amountResult.Value));
        }

        bool alreadyReserved = await promotionRepository
            .HasBudgetUsageForOrderGroupAsync(request.OrderGroupId, promotionIds, cancellationToken)
            .ConfigureAwait(false);
        if (alreadyReserved)
        {
            PricingTelemetry.PromotionBudgetReservations.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "conflict"));
            return Result.Failure<ReservePromotionBudgetsResultDto>(PromotionErrors.UsageAlreadyExists);
        }

        AtomicPromotionBudgetReserveResult reserveResult = await atomicCouponCounter
            .TryReservePromotionBudgetsAsync(budgetRequests, cancellationToken)
            .ConfigureAwait(false);

        if (!reserveResult.Succeeded)
        {
            Error error = reserveResult.Error ?? PromotionErrors.BudgetExhausted;
            PricingTelemetry.PromotionBudgetReservations.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "rejected"),
                new KeyValuePair<string, object?>("error_code", error.Code));

            return Result.Success(new ReservePromotionBudgetsResultDto(
                Succeeded: false,
                UsageIds: [],
                FailedPromotionId: reserveResult.FailedPromotionId?.Value,
                ErrorCode: error.Code,
                ErrorDescription: error.Description));
        }

        List<Guid> usageIds = new(reserveResult.Reserved.Count);
        foreach (ReservedPromotionBudgetSnapshot snapshot in reserveResult.Reserved)
        {
            Result<PromotionBudgetUsage> created = PromotionBudgetUsage.Create(
                snapshot.PromotionId,
                snapshot.StoreId,
                request.OrderGroupId,
                request.BuyerId,
                snapshot.AmountReserved,
                timeProvider);

            if (created.IsFailure)
            {
                return Result.Failure<ReservePromotionBudgetsResultDto>(created.Error);
            }

            promotionRepository.AddBudgetUsage(created.Value);
            usageIds.Add(created.Value.Id.Value);

            if (snapshot.JustExhausted && snapshot.TotalBudgetMinorUnits.HasValue && outbox is not null)
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                Guid eventId = StronglyTypedId.NewGuid(timeProvider);
                PromotionBudgetExhaustedIntegrationEvent exhaustedEvent = new(
                    eventId,
                    now,
                    snapshot.PromotionId.Value,
                    snapshot.StoreId,
                    snapshot.TotalBudgetMinorUnits.Value,
                    snapshot.SpentMinorUnitsAfter,
                    snapshot.AmountReserved.Currency.Code);

                await outbox.EnqueueAsync(
                    eventId,
                    PricingEventTypes.PromotionBudgetExhausted,
                    version: 1,
                    now,
                    snapshot.PromotionId.Value.ToString("D"),
                    aggregateVersion: now.ToUnixTimeMilliseconds(),
                    exhaustedEvent,
                    cancellationToken).ConfigureAwait(false);

                PricingTelemetry.PromotionBudgetsExhausted.Add(1);
                if (logger is not null)
                {
                    PricingTelemetry.PromotionBudgetExhausted(
                        logger,
                        snapshot.PromotionId.Value,
                        snapshot.StoreId,
                        snapshot.TotalBudgetMinorUnits.Value,
                        snapshot.AmountReserved.Currency.Code);
                }
            }
        }

        PricingTelemetry.PromotionBudgetReservations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "succeeded"));

        return Result.Success(new ReservePromotionBudgetsResultDto(
            Succeeded: true,
            UsageIds: usageIds,
            FailedPromotionId: null,
            ErrorCode: null,
            ErrorDescription: null));
    }
}
