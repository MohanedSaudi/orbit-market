using System.Diagnostics;

using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;

internal sealed record ListBuyerOrdersQuery(
    Guid BuyerId,
    string? Status = null,
    int Limit = 50) : IQuery<ListBuyerOrdersResponse>;

internal sealed record BuyerOrderSummary(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid StoreId,
    string Status,
    long SubtotalMinorUnits,
    long ShippingFeeMinorUnits,
    long TotalMinorUnits,
    string CurrencyCode,
    int ActiveLineCount,
    int TotalItemQuantity,
    DateTimeOffset PlacedAt,
    DateTimeOffset? ConfirmedAt,
    DateTimeOffset? PackedAt,
    DateTimeOffset? ShippedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? CancelledAt);

internal sealed record ListBuyerOrdersResponse(
    Guid BuyerId,
    IReadOnlyList<BuyerOrderSummary> Orders);

internal sealed class ListBuyerOrdersQueryValidator : AbstractValidator<ListBuyerOrdersQuery>
{
    public ListBuyerOrdersQueryValidator()
    {
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
        RuleFor(x => x.Status)
            .Must(static s => !int.TryParse(s, out _) && Enum.TryParse<SubOrderStatus>(s, ignoreCase: true, out _))
            .WithMessage("Status must be a valid SubOrderStatus name.")
            .When(x => !string.IsNullOrWhiteSpace(x.Status));
    }
}

internal sealed class ListBuyerOrdersQueryHandler(IOrderReadRepository orderReadRepository)
    : IQueryHandler<ListBuyerOrdersQuery, ListBuyerOrdersResponse>
{
    public async Task<Result<ListBuyerOrdersResponse>> HandleAsync(
        ListBuyerOrdersQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.buyer.list_orders");
        activity?.SetTag("orbit.ordering.buyer_id", request.BuyerId);

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(request.Status) &&
            Enum.TryParse<SubOrderStatus>(request.Status.Trim(), ignoreCase: true, out SubOrderStatus parsed))
        {
            normalizedStatus = parsed.ToString();
        }

        IReadOnlyList<BuyerOrderSummary> orders = await orderReadRepository
            .ListBuyerOrdersAsync(request.BuyerId, normalizedStatus, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        OrderTelemetry.OrderQueriesCounter.Add(1, new KeyValuePair<string, object?>("query", "buyer_orders"));
        return Result.Success(new ListBuyerOrdersResponse(request.BuyerId, orders));
    }
}
