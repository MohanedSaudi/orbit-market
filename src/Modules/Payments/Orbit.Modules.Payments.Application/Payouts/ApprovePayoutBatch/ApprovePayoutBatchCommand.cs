using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.ApprovePayoutBatch;

internal sealed record ApprovePayoutBatchCommand(
    Guid PayoutBatchId,
    Guid ApproverId) : ICommand<PayoutBatchDto>;

internal sealed class ApprovePayoutBatchCommandValidator : AbstractValidator<ApprovePayoutBatchCommand>
{
    public ApprovePayoutBatchCommandValidator()
    {
        RuleFor(x => x.PayoutBatchId).NotEmpty();
        RuleFor(x => x.ApproverId).NotEmpty();
    }
}

internal sealed class ApprovePayoutBatchCommandHandler(
    IPayoutBatchRepository payoutBatchRepository,
    TimeProvider timeProvider,
    ILogger<ApprovePayoutBatchCommandHandler> logger)
    : ICommandHandler<ApprovePayoutBatchCommand, PayoutBatchDto>
{
    public async Task<Result<PayoutBatchDto>> HandleAsync(
        ApprovePayoutBatchCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.approve_batch");
        activity?.SetTag("orbit.payments.payout_batch.id", request.PayoutBatchId);

        PayoutBatch? batch = await payoutBatchRepository
            .GetByIdAsync(PayoutBatchId.From(request.PayoutBatchId), cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return PayoutErrors.BatchNotFound;
        }

        Result approveResult = batch.Approve(request.ApproverId, timeProvider);
        if (approveResult.IsFailure)
        {
            PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "approve"),
                new KeyValuePair<string, object?>("outcome", approveResult.Error.Code));
            return approveResult.Error;
        }

        PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "approve"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PayoutBatchApproved(
            logger,
            batch.Id.Value,
            batch.ReviewedBy!.Value,
            request.ApproverId,
            batch.Lines.Count,
            batch.TotalAmount.MinorUnits,
            batch.Currency.Code);

        return Result.Success(PayoutBatchMapper.ToDto(batch));
    }
}
