using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;

namespace Orbit.Modules.Ordering.Application.Carts.ExpireCarts;

internal interface IExpiredCartBatchClaimer
{
    Task<IReadOnlyList<Cart>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}

internal sealed record ExpireCartsCommand(int BatchSize = 100) : ICommand<ExpireCartsResult>;

internal sealed record ExpireCartsResult(int ExpiredCount);

internal sealed class ExpireCartsCommandValidator : AbstractValidator<ExpireCartsCommand>
{
    public const int MaxBatchSize = 1000;

    public ExpireCartsCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}

internal sealed class ExpireCartsCommandHandler(
    IExpiredCartBatchClaimer batchClaimer,
    TimeProvider timeProvider,
    ILogger<ExpireCartsCommandHandler> logger)
    : ICommandHandler<ExpireCartsCommand, ExpireCartsResult>
{
    public async Task<Result<ExpireCartsResult>> HandleAsync(
        ExpireCartsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.expire_batch");
        activity?.SetTag("orbit.ordering.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<Cart> claimed = await batchClaimer
            .ClaimExpiredBatchAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int expiredCount = 0;
        foreach (Cart cart in claimed)
        {
            if (cart.Expire(timeProvider).IsSuccess)
            {
                expiredCount++;
            }
        }

        activity?.SetTag("orbit.ordering.expired_count", expiredCount);
        if (expiredCount > 0)
        {
            CartTelemetry.CartsExpired.Add(expiredCount);
            CartTelemetry.CartsExpiredBatch(logger, expiredCount);
        }

        return Result.Success(new ExpireCartsResult(expiredCount));
    }
}
