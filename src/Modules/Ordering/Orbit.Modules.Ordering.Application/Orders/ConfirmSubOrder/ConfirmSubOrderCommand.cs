using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.ConfirmSubOrder;

internal sealed record ConfirmSubOrderCommand(
    Guid SubOrderId,
    Guid ActorUserId) : ICommand<SubOrderTransitionResponse>;

internal sealed class ConfirmSubOrderCommandValidator : AbstractValidator<ConfirmSubOrderCommand>
{
    public ConfirmSubOrderCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class ConfirmSubOrderCommandHandler(
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<ConfirmSubOrderCommandHandler> logger)
    : ICommandHandler<ConfirmSubOrderCommand, SubOrderTransitionResponse>
{
    public async Task<Result<SubOrderTransitionResponse>> HandleAsync(
        ConfirmSubOrderCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.sub_order.confirm");
        activity?.SetTag("orbit.ordering.sub_order_id", request.SubOrderId);

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(request.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return Result.Failure<SubOrderTransitionResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        activity?.SetTag("orbit.ordering.store_id", subOrder.StoreId);

        Result<bool> membership = await vendorsGateway
            .IsStoreMemberAsync(subOrder.StoreId, request.ActorUserId, cancellationToken)
            .ConfigureAwait(false);
        if (membership.IsFailure)
        {
            return Result.Failure<SubOrderTransitionResponse>(membership.Error);
        }

        if (!membership.Value)
        {
            OrderTelemetry.StoreMembershipDenied(logger, "ConfirmSubOrder", subOrder.StoreId, request.ActorUserId);
            return Result.Failure<SubOrderTransitionResponse>(OrderUseCaseErrors.UnauthorizedStoreAction);
        }

        Result confirmResult = subOrder.Confirm(timeProvider);
        if (confirmResult.IsFailure)
        {
            return Result.Failure<SubOrderTransitionResponse>(confirmResult.Error);
        }

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "confirm"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.SubOrderConfirmed(logger, subOrder.Id.Value, subOrder.StoreId, request.ActorUserId);

        return Result.Success(new SubOrderTransitionResponse(
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            subOrder.Status.ToString(),
            subOrder.ConfirmedAt!.Value));
    }
}
