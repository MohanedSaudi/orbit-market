using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Disputes.SupportRefunds;

internal sealed record DecideSupportRefundCommand(
    Guid SupportRefundRequestId,
    bool Approve,
    string? Note,
    Guid ActorId,
    string ActorRole) : ICommand<SupportRefundRequestDto>;

internal sealed class DecideSupportRefundCommandValidator : AbstractValidator<DecideSupportRefundCommand>
{
    public DecideSupportRefundCommandValidator()
    {
        RuleFor(x => x.SupportRefundRequestId).NotEmpty();
        RuleFor(x => x.ActorId).NotEmpty();
        RuleFor(x => x.ActorRole).NotEmpty().MaximumLength(SupportRefundRequest.MaxRoleLength);
        RuleFor(x => x.Note)
            .NotEmpty()
            .MaximumLength(SupportRefundRequest.MaxReasonLength)
            .When(x => !x.Approve);
        RuleFor(x => x.Note)
            .MaximumLength(SupportRefundAuditEntry.MaxNoteLength)
            .When(x => x.Approve && !string.IsNullOrWhiteSpace(x.Note));
    }
}

internal sealed class DecideSupportRefundCommandHandler(
    ISupportRefundRequestRepository supportRefundRepository,
    IPaymentIntentRepository paymentIntentRepository,
    SupportRefundExecutor refundExecutor,
    TimeProvider timeProvider,
    ILogger<DecideSupportRefundCommandHandler> logger)
    : ICommandHandler<DecideSupportRefundCommand, SupportRefundRequestDto>
{
    public async Task<Result<SupportRefundRequestDto>> HandleAsync(
        DecideSupportRefundCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.disputes.decide_support_refund");
        activity?.SetTag("orbit.payments.support_refund_id", request.SupportRefundRequestId);
        activity?.SetTag("orbit.payments.actor_id", request.ActorId);

        SupportRefundRequest? refundRequest = await supportRefundRepository
            .GetByIdAsync(SupportRefundRequestId.From(request.SupportRefundRequestId), cancellationToken)
            .ConfigureAwait(false);
        if (refundRequest is null)
        {
            return DisputeErrors.SupportRefundNotFound;
        }

        if (request.Approve)
        {
            Result approveResult = refundRequest.Approve(
                request.ActorId,
                request.ActorRole,
                request.Note,
                timeProvider);
            if (approveResult.IsFailure)
            {
                return approveResult.Error;
            }

            PaymentIntent? intent = await paymentIntentRepository
                .GetByIdAsync(refundRequest.PaymentIntentId, cancellationToken)
                .ConfigureAwait(false);
            if (intent is null)
            {
                return Error.NotFound("Payments.PaymentIntentNotFound", $"Payment intent '{refundRequest.PaymentIntentId.Value}' was not found.");
            }

            Result executeResult = await refundExecutor
                .ExecuteAsync(refundRequest, intent, request.ActorId, request.ActorRole, cancellationToken)
                .ConfigureAwait(false);
            if (executeResult.IsFailure)
            {
                return executeResult.Error;
            }
        }
        else
        {
            Result rejectResult = refundRequest.Reject(
                request.ActorId,
                request.ActorRole,
                request.Note ?? string.Empty,
                timeProvider);
            if (rejectResult.IsFailure)
            {
                return rejectResult.Error;
            }
        }

        string status = refundRequest.Status.ToString();
        string fundingSource = refundRequest.FundingSource.ToString();
        PaymentsApplicationTelemetry.SupportRefundDecisions.Add(
            1,
            new KeyValuePair<string, object?>("status", status),
            new KeyValuePair<string, object?>("funding_source", fundingSource));
        PaymentsApplicationTelemetry.SupportRefundDecisionAudited(
            logger,
            refundRequest.Id.Value,
            refundRequest.SubOrderId,
            status,
            request.ActorId,
            request.ActorRole,
            refundRequest.RefundAmount.MinorUnits,
            refundRequest.RefundAmount.Currency.Code,
            fundingSource);

        return Result.Success(DisputeDtoMapper.ToDto(refundRequest));
    }
}
