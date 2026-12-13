using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Disputes.SupportRefunds;

internal sealed record RequestSupportRefundCommand(
    Guid SubOrderId,
    long RefundAmountMinorUnits,
    string CurrencyCode,
    string Reason,
    Guid RequestedBy,
    string RequestedByRole) : ICommand<SupportRefundRequestDto>;

internal sealed class RequestSupportRefundCommandValidator : AbstractValidator<RequestSupportRefundCommand>
{
    public RequestSupportRefundCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.RefundAmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(SupportRefundRequest.MaxReasonLength);
        RuleFor(x => x.RequestedBy).NotEmpty();
        RuleFor(x => x.RequestedByRole).NotEmpty().MaximumLength(SupportRefundRequest.MaxRoleLength);
    }
}

internal sealed class RequestSupportRefundCommandHandler(
    IOrderingApi orderingApi,
    IPaymentIntentRepository paymentIntentRepository,
    ISupportRefundRequestRepository supportRefundRepository,
    SupportRefundExecutor refundExecutor,
    IOptions<DisputeOptions> options,
    TimeProvider timeProvider,
    ILogger<RequestSupportRefundCommandHandler> logger)
    : ICommandHandler<RequestSupportRefundCommand, SupportRefundRequestDto>
{
    public async Task<Result<SupportRefundRequestDto>> HandleAsync(
        RequestSupportRefundCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.disputes.request_support_refund");
        activity?.SetTag("orbit.payments.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.payments.actor_id", request.RequestedBy);

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return DisputeErrors.SubOrderNotFound;
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Currency currency = currencyResult.Value;
        if (!string.Equals(subOrder.CurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase))
        {
            return DisputeErrors.CurrencyMismatch;
        }

        Result<Money> refundMoneyResult = Money.FromMinorUnits(request.RefundAmountMinorUnits, currency);
        if (refundMoneyResult.IsFailure)
        {
            return refundMoneyResult.Error;
        }

        Money refundAmount = refundMoneyResult.Value;
        if (refundAmount.MinorUnits > subOrder.TotalMinorUnits)
        {
            return PaymentErrors.RefundExceedsCapture;
        }

        SupportRefundOrderEligibility eligibility = ResolveOrderEligibility(subOrder, timeProvider.GetUtcNow());
        if (eligibility == SupportRefundOrderEligibility.NotDelivered)
        {
            PaymentsApplicationTelemetry.SupportRefundDecisionAudited(
                logger,
                Guid.Empty,
                request.SubOrderId,
                "RedirectedToCancelFlow",
                request.RequestedBy,
                request.RequestedByRole,
                refundAmount.MinorUnits,
                currency.Code,
                "None");
            return DisputeErrors.UseCancelFlow;
        }

        if (eligibility == SupportRefundOrderEligibility.Ineligible)
        {
            PaymentsApplicationTelemetry.SupportRefundDecisionAudited(
                logger,
                Guid.Empty,
                request.SubOrderId,
                "RejectedIneligibleOrder",
                request.RequestedBy,
                request.RequestedByRole,
                refundAmount.MinorUnits,
                currency.Code,
                "None");
            return DisputeErrors.OrderNotEligibleForSupportRefund;
        }

        PaymentIntent? intent = await paymentIntentRepository
            .GetByOrderGroupIdAsync(subOrder.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            return Error.NotFound("Payments.PaymentIntentNotFound", $"Payment intent for order group '{subOrder.OrderGroupId}' was not found.");
        }

        if (intent.Amount.Currency != currency)
        {
            return DisputeErrors.CurrencyMismatch;
        }

        if (intent.CapturedAmount.MinorUnits <= 0)
        {
            return DisputeErrors.PaymentNotCaptured;
        }

        if (refundAmount.MinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            return PaymentErrors.RefundExceedsCapture;
        }

        Money agentLimit = options.Value.ResolveAgentLimit(currency);
        Result<SupportRefundRequest> openResult = SupportRefundRequest.Open(
            intent.Id,
            subOrder.OrderGroupId,
            subOrder.SubOrderId,
            subOrder.BuyerId,
            subOrder.StoreId,
            refundAmount,
            agentLimit,
            eligibility,
            request.Reason,
            request.RequestedBy,
            request.RequestedByRole,
            timeProvider);
        if (openResult.IsFailure)
        {
            return openResult.Error;
        }

        SupportRefundRequest refundRequest = openResult.Value;

        if (refundRequest.Status == SupportRefundStatus.Approved)
        {
            Result executeResult = await refundExecutor
                .ExecuteAsync(refundRequest, intent, request.RequestedBy, request.RequestedByRole, cancellationToken)
                .ConfigureAwait(false);
            if (executeResult.IsFailure)
            {
                return executeResult.Error;
            }
        }

        await supportRefundRepository.AddAsync(refundRequest, cancellationToken).ConfigureAwait(false);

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
            request.RequestedBy,
            request.RequestedByRole,
            refundRequest.RefundAmount.MinorUnits,
            currency.Code,
            fundingSource);

        return Result.Success(DisputeDtoMapper.ToDto(refundRequest));
    }

    internal static SupportRefundOrderEligibility ResolveOrderEligibility(
        SubOrderSummaryDto subOrder,
        DateTimeOffset nowUtc)
    {
        if (string.Equals(subOrder.Status, "Pending", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subOrder.Status, "Confirmed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subOrder.Status, "Packed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subOrder.Status, "Shipped", StringComparison.OrdinalIgnoreCase))
        {
            return SupportRefundOrderEligibility.NotDelivered;
        }

        if (string.Equals(subOrder.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return SupportRefundOrderEligibility.WindowClosed;
        }

        if (string.Equals(subOrder.Status, "Delivered", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subOrder.Status, "ReturnRequested", StringComparison.OrdinalIgnoreCase))
        {
            if (subOrder.ReturnWindowClosesAt.HasValue
                && nowUtc > subOrder.ReturnWindowClosesAt.Value.ToUniversalTime())
            {
                return SupportRefundOrderEligibility.WindowClosed;
            }

            return SupportRefundOrderEligibility.DeliveredWindowOpen;
        }

        return SupportRefundOrderEligibility.Ineligible;
    }
}
