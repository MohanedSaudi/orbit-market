using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.ExpirePromotions;

internal sealed record ExpirePromotionsCommand(int BatchSize = 100) : ICommand<ExpirePromotionsResultDto>;

internal sealed class ExpirePromotionsCommandValidator : AbstractValidator<ExpirePromotionsCommand>
{
    public const int MaxBatchSize = 500;

    public ExpirePromotionsCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}

internal sealed class ExpirePromotionsCommandHandler(
    IPromotionRepository promotionRepository,
    TimeProvider timeProvider,
    ILogger<ExpirePromotionsCommandHandler> logger) : ICommandHandler<ExpirePromotionsCommand, ExpirePromotionsResultDto>
{
    public async Task<Result<ExpirePromotionsResultDto>> HandleAsync(
        ExpirePromotionsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.expire_promotions");
        DateTimeOffset now = timeProvider.GetUtcNow();

        IReadOnlyList<Promotion> candidates = await promotionRepository
            .GetExpiredActiveAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int expiredCount = 0;
        foreach (Promotion promotion in candidates)
        {
            Result expireResult = promotion.Expire(timeProvider);
            if (expireResult.IsSuccess)
            {
                expiredCount++;
            }
        }

        if (expiredCount > 0)
        {
            PricingTelemetry.PromotionsExpired.Add(expiredCount);
            PricingTelemetry.PromotionsExpiredBatch(logger, expiredCount);
        }

        activity?.SetTag("orbit.pricing.expired_count", expiredCount);
        return Result.Success(new ExpirePromotionsResultDto(expiredCount));
    }
}
