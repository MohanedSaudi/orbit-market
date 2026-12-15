using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.ReviewPayoutBatch;

internal sealed record ReviewPayoutBatchCommand(
    Guid PayoutBatchId,
    Guid ReviewerId) : ICommand<PayoutBatchDto>;

internal sealed class ReviewPayoutBatchCommandValidator : AbstractValidator<ReviewPayoutBatchCommand>
{
    public ReviewPayoutBatchCommandValidator()
    {
        RuleFor(x => x.PayoutBatchId).NotEmpty();
        RuleFor(x => x.ReviewerId).NotEmpty();
    }
}

internal sealed class ReviewPayoutBatchCommandHandler(
    IPayoutBatchRepository payoutBatchRepository,
    TimeProvider timeProvider,
    ILogger<ReviewPayoutBatchCommandHandler> logger)
    : ICommandHandler<ReviewPayoutBatchCommand, PayoutBatchDto>
{
    public async Task<Result<PayoutBatchDto>> HandleAsync(
        ReviewPayoutBatchCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.review_batch");
        activity?.SetTag("orbit.payments.payout_batch.id", request.PayoutBatchId);

        PayoutBatch? batch = await payoutBatchRepository
            .GetByIdAsync(PayoutBatchId.From(request.PayoutBatchId), cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return PayoutErrors.BatchNotFound;
        }

        Result reviewResult = batch.Review(request.ReviewerId, timeProvider);
        if (reviewResult.IsFailure)
        {
            return reviewResult.Error;
        }

        PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "review"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PayoutBatchReviewed(
            logger,
            batch.Id.Value,
            request.ReviewerId,
            batch.Lines.Count,
            batch.TotalAmount.MinorUnits,
            batch.Currency.Code);

        return Result.Success(PayoutBatchMapper.ToDto(batch));
    }
}
