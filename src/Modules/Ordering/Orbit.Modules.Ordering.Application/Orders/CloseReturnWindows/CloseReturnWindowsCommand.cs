using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.CloseReturnWindows;

internal interface IReturnWindowBatchClaimer
{
    Task<IReadOnlyList<SubOrder>> ClaimElapsedBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}

internal sealed record CloseReturnWindowsCommand(int BatchSize = 100) : ICommand<CloseReturnWindowsResult>;

internal sealed record CloseReturnWindowsResult(int ClosedCount);

internal sealed class CloseReturnWindowsCommandValidator : AbstractValidator<CloseReturnWindowsCommand>
{
    public const int MaxBatchSize = 1000;

    public CloseReturnWindowsCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}

internal sealed class CloseReturnWindowsCommandHandler(
    IReturnWindowBatchClaimer batchClaimer,
    TimeProvider timeProvider,
    ILogger<CloseReturnWindowsCommandHandler> logger)
    : ICommandHandler<CloseReturnWindowsCommand, CloseReturnWindowsResult>
{
    public async Task<Result<CloseReturnWindowsResult>> HandleAsync(
        CloseReturnWindowsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.orders.close_return_windows_batch");
        activity?.SetTag("orbit.ordering.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<SubOrder> claimed = await batchClaimer
            .ClaimElapsedBatchAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int closedCount = 0;
        foreach (SubOrder subOrder in claimed)
        {
            if (subOrder.CloseReturnWindow(timeProvider).IsSuccess)
            {
                closedCount++;
            }
        }

        activity?.SetTag("orbit.ordering.closed_count", closedCount);
        if (closedCount > 0)
        {
            OrderTelemetry.ReturnWindowsClosedCounter.Add(closedCount);
            OrderTelemetry.ReturnWindowsClosedBatch(logger, closedCount);
        }

        return Result.Success(new CloseReturnWindowsResult(closedCount));
    }
}
