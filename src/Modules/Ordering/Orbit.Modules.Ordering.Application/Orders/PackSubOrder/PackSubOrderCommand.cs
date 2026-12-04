using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.PackSubOrder;

internal sealed record PackSubOrderCommand(
    Guid SubOrderId,
    Guid ActorUserId) : ICommand<SubOrderTransitionResponse>;

internal sealed class PackSubOrderCommandValidator : AbstractValidator<PackSubOrderCommand>
{
    public PackSubOrderCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class PackSubOrderCommandHandler(
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<PackSubOrderCommandHandler> logger)
    : ICommandHandler<PackSubOrderCommand, SubOrderTransitionResponse>
{
    public async Task<Result<SubOrderTransitionResponse>> HandleAsync(
        PackSubOrderCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.sub_order.pack");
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
            OrderTelemetry.StoreMembershipDenied(logger, "PackSubOrder", subOrder.StoreId, request.ActorUserId);
            return Result.Failure<SubOrderTransitionResponse>(OrderUseCaseErrors.UnauthorizedStoreAction);
        }

        Result packResult = subOrder.Pack(timeProvider);
        if (packResult.IsFailure)
        {
            return Result.Failure<SubOrderTransitionResponse>(packResult.Error);
        }

        OrderTelemetry.SubOrderTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "pack"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        OrderTelemetry.SubOrderPacked(logger, subOrder.Id.Value, subOrder.StoreId, request.ActorUserId);

        return Result.Success(new SubOrderTransitionResponse(
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            subOrder.Status.ToString(),
            subOrder.PackedAt!.Value));
    }
}
