using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Application.Orders.GetOrderTimeline;

internal sealed record GetOrderTimelineQuery(
    Guid SubOrderId,
    Guid ActorUserId,
    bool IsAdmin) : IQuery<GetOrderTimelineResponse>;

internal sealed record OrderTimelineEntry(
    string Milestone,
    DateTimeOffset OccurredAt,
    string? Details = null);

internal sealed record GetOrderTimelineResponse(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string CurrentStatus,
    DateTimeOffset? ReturnWindowClosesAt,
    IReadOnlyList<OrderTimelineEntry> Entries);

internal sealed class GetOrderTimelineQueryValidator : AbstractValidator<GetOrderTimelineQuery>
{
    public GetOrderTimelineQueryValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class GetOrderTimelineQueryHandler(
    IOrderReadRepository orderReadRepository,
    IVendorsStoreGateway vendorsGateway,
    ILogger<GetOrderTimelineQueryHandler> logger)
    : IQueryHandler<GetOrderTimelineQuery, GetOrderTimelineResponse>
{
    public async Task<Result<GetOrderTimelineResponse>> HandleAsync(
        GetOrderTimelineQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.order.timeline");
        activity?.SetTag("orbit.ordering.sub_order_id", request.SubOrderId);

        OrderTimelineRecord? record = await orderReadRepository
            .GetOrderTimelineRecordAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return Result.Failure<GetOrderTimelineResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        if (record.BuyerId != request.ActorUserId && !request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(record.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<GetOrderTimelineResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                OrderTelemetry.OrderAccessDenied(logger, request.SubOrderId, request.ActorUserId);
                return Result.Failure<GetOrderTimelineResponse>(OrderUseCaseErrors.OrderAccessDenied);
            }
        }

        List<OrderTimelineEntry> entries = [new("Placed", record.PlacedAt)];
        if (record.ConfirmedAt.HasValue)
        {
            entries.Add(new("Confirmed", record.ConfirmedAt.Value));
        }

        if (record.PackedAt.HasValue)
        {
            entries.Add(new("Packed", record.PackedAt.Value));
        }

        if (record.ShippedAt.HasValue)
        {
            entries.Add(new(
                "Shipped",
                record.ShippedAt.Value,
                record.ShipmentId.HasValue ? $"ShipmentId:{record.ShipmentId.Value}" : null));
        }

        if (record.DeliveredAt.HasValue)
        {
            entries.Add(new("Delivered", record.DeliveredAt.Value));
        }

        if (record.CompletedAt.HasValue)
        {
            entries.Add(new("Completed", record.CompletedAt.Value));
        }

        if (record.CancelledAt.HasValue)
        {
            entries.Add(new("Cancelled", record.CancelledAt.Value, record.CancellationReason));
        }

        entries.Sort(static (a, b) => a.OccurredAt.CompareTo(b.OccurredAt));

        OrderTelemetry.OrderQueriesCounter.Add(1, new KeyValuePair<string, object?>("query", "order_timeline"));
        return Result.Success(new GetOrderTimelineResponse(
            record.SubOrderId,
            record.OrderGroupId,
            record.BuyerId,
            record.StoreId,
            record.Status,
            record.ReturnWindowClosesAt,
            entries));
    }
}
