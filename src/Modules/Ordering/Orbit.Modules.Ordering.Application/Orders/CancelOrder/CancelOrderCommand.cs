using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.CancelOrder;

internal sealed record CancelOrderCommand(
    Guid SubOrderId,
    Guid ActorUserId,
    bool IsAdmin,
    string Reason) : ICommand<CancelOrderResponse>;

internal sealed record CancelOrderResponse(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid StoreId,
    string Status,
    long RefundableMinorUnits,
    string CurrencyCode,
    string Reason,
    DateTimeOffset CancelledAt);

internal sealed class CancelOrderCommandValidator : AbstractValidator<CancelOrderCommand>
{
    public const int MaxReasonLength = 500;

    public CancelOrderCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .Must(static reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("Cancellation reason is required.")
            .MaximumLength(MaxReasonLength);
    }
}

internal sealed class CancelOrderCommandHandler(
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<CancelOrderCommandHandler> logger)
    : ICommandHandler<CancelOrderCommand, CancelOrderResponse>
{
    public async Task<Result<CancelOrderResponse>> HandleAsync(
        CancelOrderCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.sub_order.cancel");
        activity?.SetTag("orbit.ordering.sub_order_id", request.SubOrderId);

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(request.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return Result.Failure<CancelOrderResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        activity?.SetTag("orbit.ordering.order_group_id", subOrder.OrderGroupId.Value);
        activity?.SetTag("orbit.ordering.store_id", subOrder.StoreId);

        if (subOrder.BuyerId != request.ActorUserId && !request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(subOrder.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<CancelOrderResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                OrderTelemetry.OrderCancelDenied(logger, subOrder.Id.Value, request.ActorUserId);
                return Result.Failure<CancelOrderResponse>(OrderUseCaseErrors.OrderCancelDenied);
            }
        }

        Result cancelResult = subOrder.Cancel(request.Reason, timeProvider);
        if (cancelResult.IsFailure)
        {
            OrderTelemetry.SubOrderTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "cancel"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<CancelOrderResponse>(cancelResult.Error);
        }

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "cancel"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.SubOrderCancelled(
            logger,
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            request.ActorUserId);

        return Result.Success(new CancelOrderResponse(
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            subOrder.Status.ToString(),
            subOrder.Total.MinorUnits,
            subOrder.Currency.Code,
            subOrder.CancellationReason!,
            subOrder.CancelledAt!.Value));
    }
}
