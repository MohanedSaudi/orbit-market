using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.CancelOrderLine;

internal sealed record CancelOrderLineCommand(
    Guid SubOrderId,
    Guid OrderLineId,
    Guid ActorUserId,
    bool IsAdmin,
    string Reason) : ICommand<CancelOrderLineResponse>;

internal sealed record CancelOrderLineResponse(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid OrderLineId,
    Guid StoreId,
    Guid SkuId,
    int Quantity,
    long CancelledLineMinorUnits,
    long RemainingSubtotalMinorUnits,
    long RemainingTotalMinorUnits,
    string CurrencyCode,
    string SubOrderStatus,
    string Reason,
    DateTimeOffset CancelledAt);

internal sealed class CancelOrderLineCommandValidator : AbstractValidator<CancelOrderLineCommand>
{
    public const int MaxReasonLength = 500;

    public CancelOrderLineCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.OrderLineId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .Must(static reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("Cancellation reason is required.")
            .MaximumLength(MaxReasonLength);
    }
}

internal sealed class CancelOrderLineCommandHandler(
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<CancelOrderLineCommandHandler> logger)
    : ICommandHandler<CancelOrderLineCommand, CancelOrderLineResponse>
{
    public async Task<Result<CancelOrderLineResponse>> HandleAsync(
        CancelOrderLineCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.sub_order.cancel_line");
        activity?.SetTag("orbit.ordering.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.ordering.order_line_id", request.OrderLineId);

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(request.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return Result.Failure<CancelOrderLineResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        activity?.SetTag("orbit.ordering.order_group_id", subOrder.OrderGroupId.Value);
        activity?.SetTag("orbit.ordering.store_id", subOrder.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(subOrder.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<CancelOrderLineResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                OrderTelemetry.LineCancelDenied(logger, subOrder.Id.Value, request.OrderLineId, request.ActorUserId);
                return Result.Failure<CancelOrderLineResponse>(OrderUseCaseErrors.LineCancelDenied);
            }
        }

        OrderLineId targetLineId = OrderLineId.From(request.OrderLineId);
        Result cancelResult = subOrder.CancelLine(targetLineId, request.Reason, timeProvider);
        if (cancelResult.IsFailure)
        {
            OrderTelemetry.SubOrderTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "cancel_line"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<CancelOrderLineResponse>(cancelResult.Error);
        }

        OrderLine cancelledLine = subOrder.Lines.Single(line => line.Id == targetLineId);

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "cancel_line"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.OrderLineCancelled(
            logger,
            cancelledLine.Id.Value,
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            cancelledLine.SkuId,
            request.ActorUserId);

        return Result.Success(new CancelOrderLineResponse(
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            cancelledLine.Id.Value,
            subOrder.StoreId,
            cancelledLine.SkuId,
            cancelledLine.Quantity.Value,
            cancelledLine.LineTotal.MinorUnits,
            subOrder.Subtotal.MinorUnits,
            subOrder.Total.MinorUnits,
            subOrder.Currency.Code,
            subOrder.Status.ToString(),
            cancelledLine.CancellationReason!,
            cancelledLine.CancelledAt!.Value));
    }
}
